$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $compiler)) { throw 'Der .NET-Framework-C#-Compiler wurde nicht gefunden.' }
& $compiler /nologo /target:winexe /win32icon:TwitchTRA.ico /optimize+ /out:TwitchTRA.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.dll /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll /reference:System.Security.dll Program.cs Core.cs AppConfig.cs Moderation.cs Updater.cs
if ($LASTEXITCODE -ne 0) { throw 'Build fehlgeschlagen.' }
Write-Host 'Erstellt: TwitchTRA.exe'
