using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace VehicleRegister;

internal static class DesktopApp
{
    [STAThread]
    private static void Main()
    {
        const string instance = @"Local\VehicleRegister"
#if DEBUG
            + ".Dev"
#endif
            ;
        using var mutex = new Mutex(true, instance, out var first);
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".Activate");
        if (!first)
        {
            activate.Set();
            return;
        }

        var app = new Application();
        var name = instance.Split('\\')[1];
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
        try
        {
            using var storage = new LocalStorage(directory);
            var window = new RegisterWindow(storage, directory);
            var signal = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) =>
                app.Dispatcher.BeginInvoke(() =>
                {
                    if (window.WindowState == WindowState.Minimized)
                        window.WindowState = WindowState.Normal;
                    window.Activate();
                }), null, Timeout.Infinite, false);
            try
            {
                app.Run(window);
            }
            finally
            {
                signal.Unregister(null);
            }
        }
        catch (InvalidOperationException error)
        {
            MessageBox.Show(error.Message, "Vehicle Register", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception)
        {
            MessageBox.Show("Vehicle Register couldn't open its local data. Check that this Windows account can access the data folder, then try again.",
                "Vehicle Register", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

internal sealed class RegisterWindow : Window
{
    private const string Home = "https://vehicle-register.invalid/index.html";
    private const int FileLimit = 20 * 1024 * 1024;
    private readonly WebView2 web = new()
    {
        DefaultBackgroundColor = System.Drawing.Color.FromArgb(242, 243, 255)
    };
    private readonly LocalStorage storage;
    private readonly UpdateService updater;
    private LedgerStore store => storage.Store;
    private DriveBackup driveBackup => new(storage.Folder);
    private readonly Dictionary<string, PickedDocument> pending = new();
    private PdfDocument? openPdf;
    private IRandomAccessStream? pdfStream;
    private int previewSession;
    private bool backupRunning;

    public RegisterWindow(LocalStorage storage, string directory)
    {
        this.storage = storage;
        updater = new UpdateService(directory);
        Title = "Vehicle Register";
        Width = Math.Min(1320, SystemParameters.WorkArea.Width);
        Height = Math.Min(870, SystemParameters.WorkArea.Height);
        MinWidth = 520;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(242, 243, 255));
        Content = web;
        Loaded += async (_, _) => await Initialize(directory);
        Closing += (_, e) => e.Cancel = backupRunning;
        Closed += (_, _) =>
        {
            ClosePreview();
            web.Dispose();
            updater.Dispose();
        };
    }

    private async Task Initialize(string directory)
    {
        try
        {
            var options = new CoreWebView2EnvironmentOptions("--disable-background-networking");
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(directory, "WebView"), options: options);
            await web.EnsureCoreWebView2Async(environment);
            var browser = web.CoreWebView2;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            browser.Settings.IsBuiltInErrorPageEnabled = false;
            browser.Settings.IsGeneralAutofillEnabled = false;
            browser.Settings.IsPasswordAutosaveEnabled = false;
            browser.SetVirtualHostNameToFolderMapping("vehicle-register.invalid",
                Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.Deny);
            browser.NavigationStarting += (_, e) => e.Cancel = e.Uri != Home;
            browser.FrameNavigationStarting += (_, e) => e.Cancel = true;
            browser.NewWindowRequested += (_, e) => e.Handled = true;
            browser.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            browser.DownloadStarting += (_, e) => e.Cancel = true;
            browser.WebMessageReceived += OnMessage;
            browser.Navigate(Home);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "Microsoft Edge WebView2 Runtime is required. Install the Evergreen Runtime and reopen Vehicle Register.",
                Title, MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
        catch (Exception)
        {
            MessageBox.Show(this, "The Vehicle Register window couldn't start. Close the app and try again.",
                Title, MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (args.Source != Home)
            return;
        using var message = JsonDocument.Parse(args.WebMessageAsJson);
        var request = message.RootElement;
        var sequence = request.GetProperty("sequence").GetInt32();
        try
        {
            object? result = request.GetProperty("action").GetString() switch
            {
                "list" => store.List(),
                "theme" => ApplyTheme(request.GetProperty("dark").GetBoolean()),
                "startupInfo" => await Task.Run(StartupRegistration.IsEnabled),
                "setStartup" => await SetStartup(request.GetProperty("enabled").GetBoolean()),
                "appVersion" => updater.CurrentVersion,
                "checkUpdate" => await CheckUpdate(),
                "installUpdate" => await InstallUpdate(),
                "openReleases" => OpenReleases(),
                "backupInfo" => driveBackup.GetInfo(store),
                "storageInfo" => new StorageInfo(storage.Folder),
                "moveStorage" => await MoveStorage(String(request, "folder")),
                "browseBackup" => await BrowseFolder(String(request, "folder")),
                "writeBackup" => await RunBackup(request, restore: false),
                "restoreBackup" => await RunBackup(request, restore: true),
                "attach" => await AttachDocument(request),
                "drop" => pending.Remove(String(request, "token")),
                "save" => Save(request),
                "preview" => await Preview(request),
                "saveCopy" => await SaveCopy(request),
                "thumbnail" => Thumbnail(request),
                "page" => await RenderPage(request.GetProperty("page").GetInt32(), request.GetProperty("session").GetInt32()),
                "closePreview" => ClosePreview(),
                _ => throw new InvalidOperationException("Unknown action.")
            };
            Respond(new { sequence, result });
        }
        catch (InvalidOperationException error)
        {
            Respond(new { sequence, error = error.Message });
        }
        catch (Exception)
        {
            Respond(new { sequence, error = "Vehicle Register couldn't complete this action. Check the file or try again." });
        }
    }

    private void Respond(object response)
    {
        if (IsLoaded)
            web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(response, LedgerStore.Json));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref uint value, uint size);

    private bool ApplyTheme(bool dark)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        uint mode = dark ? 1u : 0u;
        uint caption = dark ? 0x2d251eu : 0xffffffu;
        uint text = dark ? 0xfbf5f2u : 0x44231eu;
        DwmSetWindowAttribute(handle, 20, ref mode, sizeof(uint));
        DwmSetWindowAttribute(handle, 35, ref caption, sizeof(uint));
        DwmSetWindowAttribute(handle, 36, ref text, sizeof(uint));
        web.DefaultBackgroundColor = dark
            ? System.Drawing.Color.FromArgb(21, 26, 32)
            : System.Drawing.Color.FromArgb(242, 243, 255);
        return true;
    }

    private async Task<bool> SetStartup(bool enabled)
    {
        if (backupRunning)
            throw new InvalidOperationException("Wait for the current operation to finish.");
        backupRunning = true;
        try
        {
            return await Task.Run(() => StartupRegistration.SetEnabled(Environment.ProcessPath!, enabled));
        }
        finally
        {
            backupRunning = false;
        }
    }

    private async Task<UpdateInfo> CheckUpdate()
    {
        if (backupRunning)
            throw new InvalidOperationException("Wait for the current operation to finish.");
        backupRunning = true;
        try
        {
            return await updater.CheckAsync();
        }
        finally
        {
            backupRunning = false;
        }
    }

    private async Task<bool> InstallUpdate()
    {
        if (backupRunning)
            throw new InvalidOperationException("Wait for the current operation to finish.");
        backupRunning = true;
        try
        {
            var installer = await updater.DownloadAsync();
            Process.Start(new ProcessStartInfo
            {
                FileName = installer,
                Arguments = "--wait-for-exit " + Environment.ProcessId,
                WorkingDirectory = Path.GetDirectoryName(installer),
                UseShellExecute = true
            });
            _ = Dispatcher.BeginInvoke(Close);
            return true;
        }
        finally
        {
            backupRunning = false;
        }
    }

    private static bool OpenReleases()
    {
        Process.Start(new ProcessStartInfo(UpdateService.ReleasesPage) { UseShellExecute = true });
        return true;
    }
    private async Task<string?> BrowseFolder(string currentFolder)
    {
        await System.Windows.Threading.Dispatcher.Yield();
        var picker = new OpenFolderDialog { Title = "Choose a folder" };
        if (Directory.Exists(currentFolder))
            picker.InitialDirectory = currentFolder;
        return picker.ShowDialog(this) == true ? picker.FolderName : null;
    }

    private async Task<StorageInfo> MoveStorage(string folder)
    {
        if (backupRunning)
            throw new InvalidOperationException("Wait for the current storage operation to finish.");
        backupRunning = true;
        try
        {
            return await Task.Run(() => storage.MoveTo(folder.Trim()));
        }
        finally
        {
            backupRunning = false;
        }
    }

    private async Task<DriveBackupInfo> RunBackup(JsonElement request, bool restore)
    {
        if (backupRunning)
            throw new InvalidOperationException("Wait for the current backup operation to finish.");
        var folder = String(request, "folder");
        var kind = String(request, "kind");
        var password = request.TryGetProperty("password", out var value) ? value.GetString() : null;
        backupRunning = true;
        try
        {
            return await Task.Run(() => restore ? driveBackup.Restore(kind, folder, password) : driveBackup.Write(kind, folder, password));
        }
        finally
        {
            backupRunning = false;
        }
    }

    private async Task<object> AttachDocument(JsonElement request)
    {
        var encoded = String(request, "contents");
        if (encoded.Length > ((FileLimit + 2) / 3) * 4)
            throw new InvalidOperationException("Choose a file between 1 byte and 20 MB.");
        var contents = Convert.FromBase64String(encoded);
        if (contents.Length == 0 || contents.Length > FileLimit)
            throw new InvalidOperationException("Choose a file between 1 byte and 20 MB.");
        var name = Path.GetFileName(String(request, "name"));
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.Any(char.IsControl))
            throw new InvalidOperationException("Choose a file with a valid name.");

        var slot = String(request, "slot");
        var type = LedgerStore.IsAdditional(slot) ? "file" : DocumentType(contents);
        if (type == "pdf" && LedgerStore.PhotoSlots.Contains(slot))
            throw new InvalidOperationException("Choose an image for a vehicle photo.");
        if (type == "pdf")
        {
            using var stream = new MemoryStream(contents, false).AsRandomAccessStream();
            await LoadPdf(stream);
        }
        else if (type == "image")
        {
            DecodeImage(contents);
        }
        var token = Guid.NewGuid().ToString("N");
        pending.Add(token, new PickedDocument(name, contents, type));
        return new { token, name };
    }

    private string? Thumbnail(JsonElement request)
    {
        var slot = String(request, "slot");
        if (!LedgerStore.PhotoSlots.Contains(slot))
            return null;
        var attachment = request.TryGetProperty("token", out var token)
            ? pending.GetValueOrDefault(token.GetString() ?? "")
            : GetStoredDocument(String(request, "id"), slot);
        if (attachment?.Type == "webp")
            return ImageUrl(attachment.Contents, "image/webp");
        if (attachment is null || attachment.Type != "image")
            return null;
        return ImageUrl(DecodeImage(attachment.Contents, 360), "image/png");
    }

    private Vehicle Save(JsonElement request)
    {
        var submission = request.GetProperty("vehicle").Deserialize<Vehicle>(LedgerStore.Json)
            ?? throw new InvalidOperationException("Enter the vehicle details.");
        var tokens = request.GetProperty("changes").Deserialize<Dictionary<string, string?>>()
            ?? new Dictionary<string, string?>();
        var changes = new Dictionary<string, PickedDocument?>();
        foreach (var (slot, token) in tokens)
        {
            if (token is null)
                changes.Add(slot, null);
            else if (pending.TryGetValue(token, out var attachment))
                changes.Add(slot, attachment);
            else
                throw new InvalidOperationException("Select the attachment again before saving.");
        }
        var saved = store.Save(submission, changes);
        foreach (var token in tokens.Values.OfType<string>())
            pending.Remove(token);
        return saved;
    }

    private PickedDocument ResolveDocument(JsonElement request) =>
        request.TryGetProperty("token", out var token)
            ? pending.GetValueOrDefault(token.GetString() ?? "")
                ?? throw new InvalidOperationException("Select the attachment again.")
            : GetStoredDocument(String(request, "id"), String(request, "slot"));

    private async Task<bool> SaveCopy(JsonElement request)
    {
        var file = ResolveDocument(request);
        if (file.Type != "file") throw new InvalidOperationException("Choose an additional document.");
        await System.Windows.Threading.Dispatcher.Yield();
        var picker = new SaveFileDialog
        {
            Title = "Save an unencrypted copy",
            FileName = Path.GetFileName(file.Name),
            AddExtension = false
        };
        if (picker.ShowDialog(this) != true) return false;
        await File.WriteAllBytesAsync(picker.FileName, file.Contents);
        return true;
    }

    private async Task<object> Preview(JsonElement request)
    {
        var session = ClosePreview();
        var (name, contents, type) = ResolveDocument(request);
        if (type == "file")
        {
            type = DocumentType(contents, additional: true);
            if (type == "file")
            {
                string? text = null;
                try { text = await Task.Run(() => PreviewText(name, contents)); }
                catch (Exception error) when (error is InvalidDataException or XmlException or IOException) { }
                return new { file = true, text };
            }
        }
        if (type == "pdf")
        {
            var stream = new MemoryStream(contents, false).AsRandomAccessStream();
            try
            {
                var password = request.TryGetProperty("password", out var value) ? value.GetString() : null;
                var document = await LoadPdf(stream, password);
                if (session != previewSession)
                    return new { };
                if (document is null)
                    return new { passwordRequired = true };
                openPdf = document;
                pdfStream = stream;
                return new { name, pages = document.PageCount, session, image = await RenderPage(1, session) };
            }
            finally
            {
                if (pdfStream != stream)
                    stream.Dispose();
            }
        }
        var image = type == "webp" ? ImageUrl(contents, "image/webp") : ImageUrl(DecodeImage(contents), "image/png");
        return new { name, pages = 1, session, image };
    }

    private PickedDocument GetStoredDocument(string id, string slot)
    {
        var document = store.GetDocument(id, slot);
        var type = LedgerStore.IsAdditional(slot) ? "file" : DocumentType(document.Contents);
        return new PickedDocument(document.Name, document.Contents, type);
    }

    private async Task<string> RenderPage(int page, int session)
    {
        var document = openPdf;
        if (session != previewSession || document is null || page < 1 || page > document.PageCount)
            throw new InvalidOperationException("This PDF page is no longer open.");

        using var pdfPage = document.GetPage((uint)(page - 1));
        using var output = new InMemoryRandomAccessStream();
        var scale = Math.Min(3, 1800 / Math.Max(pdfPage.Size.Width, pdfPage.Size.Height));
        await pdfPage.RenderToStreamAsync(output, new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, pdfPage.Size.Width * scale),
            DestinationHeight = (uint)Math.Max(1, pdfPage.Size.Height * scale),
            BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.JpegEncoderId
        });
        using var image = new MemoryStream();
        output.Seek(0);
        using var result = output.AsStreamForRead();
        await result.CopyToAsync(image);
        return ImageUrl(image.ToArray(), "image/jpeg");
    }

    private int ClosePreview()
    {
        openPdf = null;
        pdfStream?.Dispose();
        pdfStream = null;
        return ++previewSession;
    }

    private static async Task<PdfDocument?> LoadPdf(IRandomAccessStream stream, string? password = null)
    {
        try
        {
            var document = await PdfDocument.LoadFromStreamAsync(stream, password ?? "");
            if (document.PageCount == 0)
                throw new InvalidDataException();
            return document;
        }
        catch (Exception error) when (error.HResult == unchecked((int)0x8007052B))
        {
            return null;
        }
        catch (Exception)
        {
            throw new InvalidOperationException("This PDF couldn't be opened. Choose a readable PDF file.");
        }
    }

    private static byte[] DecodeImage(byte[] contents, int maxDimension = 1800)
    {
        try
        {
            using var input = new MemoryStream(contents, false);
            var frame = BitmapFrame.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
            var source = new BitmapImage();
            input.Position = 0;
            source.BeginInit();
            source.StreamSource = input;
            source.CacheOption = BitmapCacheOption.OnLoad;
            if (frame.PixelWidth >= frame.PixelHeight)
                source.DecodePixelWidth = Math.Min(maxDimension, frame.PixelWidth);
            else
                source.DecodePixelHeight = Math.Min(maxDimension, frame.PixelHeight);
            source.EndInit();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception)
        {
            throw new InvalidOperationException("This image couldn't be opened. Choose a readable image file.");
        }
    }

    private static string DocumentType(ReadOnlySpan<byte> bytes, bool additional = false)
    {
        if (bytes.StartsWith("%PDF-"u8))
            return "pdf";
        if (bytes.StartsWith("RIFF"u8) && bytes.Length > 12 && bytes[8..12].SequenceEqual("WEBP"u8))
            return "webp";
        if (bytes.StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ||
            bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47 }) ||
            bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8) || bytes.StartsWith("BM"u8) ||
            bytes.StartsWith("II*\0"u8) || bytes.StartsWith("MM\0*"u8))
            return "image";
        if (additional) return "file";
        throw new InvalidOperationException("Choose a PDF, JPG, PNG, WebP, GIF, BMP or TIFF file.");
    }

    private static string? PreviewText(string name, byte[] contents)
    {
        const int limit = 200_000;
        const string truncated = "\n\nPreview shortened. Save a copy to read the full document.";
        var extension = Path.GetExtension(name).ToLowerInvariant();
        using var stream = new MemoryStream(contents, false);
        if (extension is ".txt" or ".csv" or ".tsv" or ".md" or ".json" or ".xml" or ".log" or ".html")
        {
            using var reader = new StreamReader(stream);
            var buffer = new char[limit];
            return new string(buffer, 0, reader.ReadBlock(buffer)) + (reader.EndOfStream ? "" : truncated);
        }
        if (extension is not (".docx" or ".xlsx" or ".pptx" or ".odt" or ".ods" or ".odp"))
            return null;

        // Read only document text. Never unpack files, follow links or run embedded content.
        using var archive = new ZipArchive(stream);
        var text = new StringBuilder();
        var strings = new List<string>();
        var remaining = 8 * 1024 * 1024;
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        foreach (var entry in archive.Entries.OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName, StringComparer.Ordinal))
        {
            var path = entry.FullName;
            if (path is not ("word/document.xml" or "content.xml" or "xl/sharedStrings.xml") &&
                !path.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) &&
                !path.StartsWith("ppt/slides/slide", StringComparison.Ordinal)) continue;
            if (entry.Length > remaining) return text.Length > 0 ? text + truncated : null;
            remaining -= (int)entry.Length;
            settings.MaxCharactersInDocument = entry.Length + 1;
            using var input = entry.Open();
            using var xml = XmlReader.Create(input, settings);
            var shared = false;
            var capture = false;
            while (xml.Read())
            {
                if (xml.NodeType == XmlNodeType.Element)
                {
                    if (xml.LocalName == "c") shared = xml.GetAttribute("t") == "s";
                    capture = xml.LocalName is "t" or "v";
                }
                if (xml.NodeType == XmlNodeType.Text && (capture || path == "content.xml"))
                {
                    if (shared && int.TryParse(xml.Value, out var index) && (uint)index < strings.Count)
                        text.Append(strings[index]);
                    else
                        text.Append(xml.Value);
                }
                if (xml.NodeType == XmlNodeType.EndElement)
                {
                    if (path == "xl/sharedStrings.xml" && xml.LocalName == "si")
                    {
                        strings.Add(text.ToString());
                        text.Clear();
                    }
                    else if (xml.LocalName is "p" or "row") text.AppendLine();
                    else if (xml.LocalName == "c") text.Append('\t');
                }
                if (text.Length > limit) return text.ToString(0, limit) + truncated;
            }
            if (text.Length > 0) text.AppendLine();
        }
        return text.ToString().Trim();
    }

    private static string ImageUrl(byte[] contents, string type) => $"data:{type};base64,{Convert.ToBase64String(contents)}";

    private static string String(JsonElement request, string property) => request.GetProperty(property).GetString() ?? "";
}
