param([string]$Dotnet = "dotnet")

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root 'build\package-app'
$payload = Join-Path $root 'build\VehicleRegister.zip'
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

& $Dotnet publish (Join-Path $root 'VehicleRegister.csproj') --configuration Release --runtime win-x64 --self-contained --output $publish -p:DebugType=None -p:DebugSymbols=false --verbosity quiet
if ($LASTEXITCODE -ne 0) { throw 'Vehicle Register build failed.' }

Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path -LiteralPath $payload) { Remove-Item -LiteralPath $payload }
[IO.Compression.ZipFile]::CreateFromDirectory($publish, $payload, [IO.Compression.CompressionLevel]::Optimal, $false)

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$setup = Join-Path $artifacts 'Vehicle Register Setup.exe'
$icon = Join-Path $root 'app.ico'
$compilerArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/out:$setup",
    "/win32icon:$icon", "/resource:$payload,VehicleRegister.zip", '/reference:Microsoft.CSharp.dll',
    '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll',
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', (Join-Path $PSScriptRoot 'Setup.cs'),
    (Join-Path $root 'StartupRegistration.cs')
)
& $compiler @compilerArgs
if ($LASTEXITCODE -ne 0) { throw 'Vehicle Register Setup build failed.' }
Get-Item -LiteralPath $setup | Select-Object Name, Length
