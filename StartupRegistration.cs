using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace VehicleRegister
{
    internal static class StartupRegistration
    {
        private const string AppName = "Vehicle Register";
        private static string TaskName { get { return AppName + " (" + Environment.UserName + ")"; } }
        private static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), AppName + ".lnk"); } }
        private static string ProfileDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VehicleRegister"); } }
        private static string Preference { get { return Path.Combine(ProfileDirectory, "startup-enabled.txt"); } }

        public static bool IsEnabled()
        {
            if (File.Exists(Shortcut))
                return true;
            try
            {
                return ScheduledState() == true;
            }
            catch (COMException)
            {
                if (ReadPreference() == false)
                    return false;
                throw new InvalidOperationException("Windows startup status is unavailable. Try again later.");
            }
        }

        public static void ConfigureForInstall(string executable)
        {
            bool? scheduled = null;
            try { scheduled = ScheduledState(); }
            catch (COMException) { }
            var enabled = File.Exists(Shortcut) || (scheduled ?? ReadPreference() ?? true);
            SetEnabled(executable, enabled);
        }

        public static bool SetEnabled(string executable, bool enabled)
        {
            try
            {
                RegisterTask(executable, enabled);
                if (File.Exists(Shortcut)) File.Delete(Shortcut);
            }
            catch (COMException)
            {
                if (enabled)
                {
                    CreateShortcut(Shortcut, executable);
                }
                else
                {
                    if (!File.Exists(Shortcut) && ReadPreference() != false)
                        throw new InvalidOperationException("Windows could not disable the Vehicle Register startup task.");
                    if (File.Exists(Shortcut)) File.Delete(Shortcut);
                }
            }

            try
            {
                var scheduled = ScheduledState();
                if ((scheduled == true || File.Exists(Shortcut)) != enabled)
                    throw new InvalidOperationException("Windows did not apply the requested startup setting.");
            }
            catch (COMException)
            {
                if (File.Exists(Shortcut) != enabled)
                    throw new InvalidOperationException("Windows did not apply the requested startup setting.");
            }

            Directory.CreateDirectory(ProfileDirectory);
            File.WriteAllText(Preference, enabled ? "true" : "false");
            return enabled;
        }

        private static bool? ReadPreference()
        {
            bool enabled;
            return File.Exists(Preference) && bool.TryParse(File.ReadAllText(Preference), out enabled)
                ? (bool?)enabled
                : null;
        }

        private static dynamic Connect()
        {
            dynamic service = CreateAutomation("Schedule.Service");
            service.Connect();
            return service;
        }

        private static dynamic CreateAutomation(string program)
        {
            var type = Type.GetTypeFromProgID(program);
            if (type == null)
                throw new COMException("Windows startup automation is unavailable.");
            var instance = Activator.CreateInstance(type);
            if (instance == null)
                throw new COMException("Windows startup automation could not start.");
            return instance;
        }

        private static bool? ScheduledState()
        {
            dynamic root = Connect().GetFolder("\\");
            try
            {
                dynamic task = root.GetTask(TaskName);
                return (bool)task.Enabled;
            }
            catch (FileNotFoundException) { return null; }
            catch (COMException error)
            {
                if (error.ErrorCode == unchecked((int)0x80070002))
                    return null;
                throw;
            }
        }

        private static void RegisterTask(string executable, bool enabled)
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                dynamic service = Connect();
                dynamic root = service.GetFolder("\\");
                dynamic definition = service.NewTask(0);
                var account = identity.Name;
                definition.RegistrationInfo.Description = "Open Vehicle Register when this Windows user signs in.";
                definition.Principal.UserId = account;
                definition.Principal.LogonType = 3;
                definition.Settings.Enabled = enabled;
                definition.Settings.ExecutionTimeLimit = "PT0S";
                definition.Settings.DisallowStartIfOnBatteries = false;
                definition.Settings.StopIfGoingOnBatteries = false;
                dynamic trigger = definition.Triggers.Create(9);
                trigger.UserId = account;
                trigger.Delay = "PT10S";
                dynamic action = definition.Actions.Create(0);
                action.Path = executable;
                action.WorkingDirectory = Path.GetDirectoryName(executable);
                root.RegisterTaskDefinition(TaskName, definition, enabled ? 6 : 14, account, null, 3, null);
            }
        }

        public static void CreateShortcut(string path, string executable)
        {
            var folder = Path.GetDirectoryName(path);
            if (folder == null)
                throw new InvalidOperationException("The shortcut folder is unavailable.");
            Directory.CreateDirectory(folder);
            dynamic shell = CreateAutomation("WScript.Shell");
            dynamic shortcut = shell.CreateShortcut(path);
            shortcut.TargetPath = executable;
            shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
            shortcut.Description = AppName;
            shortcut.IconLocation = executable + ",0";
            shortcut.Save();
        }
    }
}
