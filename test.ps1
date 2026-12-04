$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$library = Join-Path $env:TEMP ("TwitchTRA-tests-{0}.dll" -f [Guid]::NewGuid().ToString('N'))
$installTest = Join-Path $env:TEMP ("TwitchTRA-install-test-{0}" -f [Guid]::NewGuid().ToString('N'))
try {
    & $compiler /nologo /target:library /out:$library /reference:System.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll /reference:System.Security.dll Core.cs Moderation.cs Updater.cs Tests.cs
    if ($LASTEXITCODE -ne 0) { throw 'Test-Kompilierung fehlgeschlagen.' }
    $assembly = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($library))
    $test = $assembly.GetType('Tests').GetMethod('Run', [System.Reflection.BindingFlags]'Static,NonPublic')
    $test.Invoke($null, [object[]]@([string]$library))
    [void][IO.Directory]::CreateDirectory($installTest)
    $target = Join-Path $installTest 'target.bin'
    $candidate = Join-Path $installTest 'candidate.bin'
    $backup = Join-Path $installTest 'backup.bin'
    $method = $assembly.GetType('TwitchTRA.GitHubUpdates').GetMethod('BuildInstallScript', [System.Reflection.BindingFlags]'Static,NonPublic')
    $hash = 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad'
    $script = $method.Invoke($null, [object[]]@([string]$target, [string]$candidate, [string]$backup, [string]$hash, [int]::MaxValue))
    $script = $script.Replace('[Windows.Forms.MessageBox]::Show(', '[Console]::WriteLine(')
    [IO.File]::WriteAllText($target, 'old')
    [IO.File]::WriteAllText($candidate, 'abc')
    & ([scriptblock]::Create("function Start-Process { }`n" + $script))
    if ([IO.File]::ReadAllText($target) -ne 'abc' -or (Test-Path -LiteralPath $backup)) { throw 'Update-Dateiersatz fehlgeschlagen.' }
    [IO.File]::WriteAllText($target, 'old')
    [IO.File]::WriteAllText($candidate, 'abc')
    & ([scriptblock]::Create("function Start-Process { throw 'Simulierter Neustartfehler' }`n" + $script))
    if ([IO.File]::ReadAllText($target) -ne 'old' -or (Test-Path -LiteralPath $backup)) { throw 'Update-Rollback fehlgeschlagen.' }
    Write-Host 'Update-Dateiersatz und Rollback bestanden.'
} finally {
    if (Test-Path -LiteralPath $library) { Remove-Item -LiteralPath $library }
    if (Test-Path -LiteralPath $installTest) {
        foreach ($name in @('target.bin', 'candidate.bin', 'backup.bin')) {
            $file = Join-Path $installTest $name
            if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
        }
        Remove-Item -LiteralPath $installTest
    }
}
