param(
    [Parameter(Mandatory)] [string] $FfmpegDirectory,
    [Parameter(Mandatory)] [string] $MediaMtxDirectory,
    [Parameter(Mandatory)] [string] $ReleaseKey,
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')] [string] $Version = '1.0.0',
    [string] $ZigPath,
    [string] $PythonPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root '.build'
$dist = Join-Path $root 'dist'
$stage = Join-Path $build 'payload'
$bin = Join-Path $stage 'bin'
New-Item -ItemType Directory -Force $build,$dist,$bin | Out-Null
if (-not $ZigPath) { $ZigPath = Join-Path $build 'native-tools\ziglang\zig.exe' }
if (-not (Test-Path -LiteralPath $ZigPath)) { throw 'Zig compiler required for the native setup launcher. Pass -ZigPath.' }
if (-not $PythonPath) { $PythonPath = Join-Path $build 'python\python.exe' }
if (-not (Test-Path -LiteralPath $PythonPath)) { throw 'Python required for native PE/integrity regression tests. Pass -PythonPath.' }
& $PythonPath (Join-Path $PSScriptRoot 'check_translations.py')
if ($LASTEXITCODE -ne 0) { throw 'Translation coverage failed' }
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$rsa = [System.Security.Cryptography.RSACryptoServiceProvider]::new(3072)
$rsa.PersistKeyInCsp = $false
if (Test-Path -LiteralPath $ReleaseKey) {
    $rsa.FromXmlString([IO.File]::ReadAllText($ReleaseKey))
} else {
    [IO.Directory]::CreateDirectory((Split-Path -Parent $ReleaseKey)) | Out-Null
    [IO.File]::WriteAllText($ReleaseKey, $rsa.ToXmlString($true))
}
$pub = Join-Path $build 'UpdatePublicKey.xml'
[IO.File]::WriteAllText($pub, $rsa.ToXmlString($false))
$versionFile = Join-Path $build 'BuildVersion.cs'
@"
[assembly: System.Reflection.AssemblyVersion("$Version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$Version.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
"@ | Set-Content -LiteralPath $versionFile -Encoding utf8NoBOM
$app = Join-Path $stage 'ZRMM-Studio.exe'
$icon = Join-Path $PSScriptRoot 'assets/studio.ico'
$windowsManifest = Join-Path $PSScriptRoot 'app.manifest'
$translations = Join-Path $PSScriptRoot 'Translations.json'
& $csc /nologo /codepage:65001 /target:winexe /platform:x64 "/out:$app" "/resource:$pub,UpdatePublicKey.xml" "/win32icon:$icon" "/resource:$icon,StudioIcon.ico" `
    "/win32manifest:$windowsManifest" `
    "/resource:$translations,Translations.json" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll `
    /r:System.Security.dll (Join-Path $PSScriptRoot 'StudioForm.cs') (Join-Path $PSScriptRoot 'StudioEngine.cs') `
    (Join-Path $PSScriptRoot 'Updates.cs') (Join-Path $PSScriptRoot 'StudioLogs.cs') (Join-Path $PSScriptRoot 'RemoteCommand.cs') `
    (Join-Path $PSScriptRoot 'StartupDiagnostics.cs') (Join-Path $PSScriptRoot 'I18n.cs') `
    (Join-Path $PSScriptRoot 'Settings.cs') (Join-Path $PSScriptRoot 'ObsControl.cs') (Join-Path $PSScriptRoot 'StudioLayout.cs') `
    (Join-Path $PSScriptRoot 'StudioSources.cs') (Join-Path $PSScriptRoot 'StudioUpdates.cs') (Join-Path $PSScriptRoot 'StudioClientSettings.cs') `
    (Join-Path $PSScriptRoot 'StudioCameras.cs') (Join-Path $PSScriptRoot 'CameraSnapshots.cs') $versionFile
if ($LASTEXITCODE -ne 0) { throw 'Windows application build failed' }
$runtimeConfig = '<?xml version="1.0"?><configuration><startup><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8"/></startup></configuration>'
[IO.File]::WriteAllText($app + '.config', $runtimeConfig)
Copy-Item -LiteralPath (Join-Path $FfmpegDirectory 'ffmpeg.exe') -Destination $bin -Force
Copy-Item -LiteralPath (Join-Path $FfmpegDirectory 'ffprobe.exe') -Destination $bin -Force
Copy-Item -LiteralPath (Join-Path $MediaMtxDirectory 'mediamtx.exe') -Destination $bin -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'mediamtx.yml') -Destination $bin -Force
foreach ($folder in @((Split-Path $FfmpegDirectory -Parent), $MediaMtxDirectory)) {
    $license = Get-ChildItem -LiteralPath $folder -File | Where-Object { $_.Name -match '^license' } | Select-Object -First 1
    if ($license) {
        $label = if ($folder -eq $MediaMtxDirectory) { 'MediaMTX' } else { 'FFmpeg' }
        Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $bin "$label-LICENSE.txt") -Force
    }
}
$zip = Join-Path $build 'payload.zip'
Compress-Archive -LiteralPath $app,($app + '.config'),$bin -DestinationPath $zip -Force -CompressionLevel Optimal
$filename = "ZRMM-Studio-$Version-Setup.exe"
$installer = Join-Path $dist $filename
$managedInstaller = Join-Path $build 'ZRMM-Studio-Setup-Managed.exe'
& $csc /nologo /codepage:65001 /target:winexe /platform:x64 "/out:$managedInstaller" "/resource:$zip,payload.zip" "/win32icon:$icon" "/resource:$icon,StudioIcon.ico" `
    "/win32manifest:$windowsManifest" `
    "/resource:$pub,UpdatePublicKey.xml" "/resource:$translations,Translations.json" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    /r:Microsoft.CSharp.dll /r:System.Security.dll (Join-Path $PSScriptRoot 'Setup.cs') (Join-Path $PSScriptRoot 'StartupDiagnostics.cs') `
    (Join-Path $PSScriptRoot 'I18n.cs') (Join-Path $PSScriptRoot 'Settings.cs') (Join-Path $PSScriptRoot 'Updates.cs') $versionFile
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
$startupTest = Join-Path $build 'test-startup.exe'
& $csc /nologo /target:exe /platform:x64 "/out:$startupTest" /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    (Join-Path $PSScriptRoot 'TestStartup.cs')
if ($LASTEXITCODE -ne 0) { throw 'Startup regression test build failed' }
& $startupTest $managedInstaller $app
if ($LASTEXITCODE -ne 0) { throw 'Installer/application startup regression test failed; release was not signed' }
$adaptiveTest = Join-Path $build 'test-adaptive.exe'
& $csc /nologo /codepage:65001 /target:exe /platform:x64 "/out:$adaptiveTest" "/resource:$translations,Translations.json" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Security.dll `
    (Join-Path $PSScriptRoot 'TestAdaptiveQuality.cs') (Join-Path $PSScriptRoot 'StudioEngine.cs') (Join-Path $PSScriptRoot 'CameraSnapshots.cs') `
    (Join-Path $PSScriptRoot 'Settings.cs') (Join-Path $PSScriptRoot 'I18n.cs') `
    (Join-Path $PSScriptRoot 'StudioLogs.cs') (Join-Path $PSScriptRoot 'RemoteCommand.cs')
if ($LASTEXITCODE -ne 0) { throw 'Adaptive quality regression build failed' }
$previousTestData = $env:ZRMM_STUDIO_DATA
try {
    $env:ZRMM_STUDIO_DATA = Join-Path $build ('adaptive-test-' + [Guid]::NewGuid().ToString('N'))
    & $adaptiveTest
    if ($LASTEXITCODE -ne 0) { throw 'Adaptive quality regression failed; release was not signed' }
} finally {
    if ($null -eq $previousTestData) { Remove-Item Env:ZRMM_STUDIO_DATA -ErrorAction SilentlyContinue }
    else { $env:ZRMM_STUDIO_DATA = $previousTestData }
}
$policyTest = Join-Path $build 'test-upload-policy.exe'
& $csc /nologo /codepage:65001 /target:exe /platform:x64 "/out:$policyTest" "/resource:$translations,Translations.json" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Security.dll `
    (Join-Path $PSScriptRoot 'TestUploadPolicy.cs') (Join-Path $PSScriptRoot 'StudioEngine.cs') (Join-Path $PSScriptRoot 'CameraSnapshots.cs') `
    (Join-Path $PSScriptRoot 'Settings.cs') (Join-Path $PSScriptRoot 'I18n.cs') `
    (Join-Path $PSScriptRoot 'StudioLogs.cs') (Join-Path $PSScriptRoot 'RemoteCommand.cs')
if ($LASTEXITCODE -ne 0) { throw 'Upload policy regression build failed' }
try {
    $env:ZRMM_STUDIO_DATA = Join-Path $build ('policy-test-' + [Guid]::NewGuid().ToString('N'))
    & $policyTest
    if ($LASTEXITCODE -ne 0) { throw 'Upload policy regression failed; release was not signed' }
} finally {
    if ($null -eq $previousTestData) { Remove-Item Env:ZRMM_STUDIO_DATA -ErrorAction SilentlyContinue }
    else { $env:ZRMM_STUDIO_DATA = $previousTestData }
}
$innerHash = [Security.Cryptography.SHA256]::Create()
try { $innerDigest = $innerHash.ComputeHash([IO.File]::ReadAllBytes($managedInstaller)) } finally { $innerHash.Dispose() }
$digestBytes = ($innerDigest | ForEach-Object { '0x{0:x2}' -f $_ }) -join ','
[IO.File]::WriteAllText((Join-Path $build 'SetupPayload.h'), "#define WIDEN_VERSION L`"$Version`"`nstatic const unsigned char payload_sha256[32] = {$digestBytes};`n")
$resource = Join-Path $build 'SetupLauncher.rc'
$nativeResource = Join-Path $build 'SetupLauncher.res'
$nativeVersion = ($Version -replace '\.', ',') + ',0'
$iconRc = $icon.Replace('\', '/')
$managedRc = $managedInstaller.Replace('\', '/')
$manifestRc = $windowsManifest.Replace('\', '/')
@"
1 ICON "$iconRc"
1 24 "$manifestRc"
101 RCDATA "$managedRc"
1 VERSIONINFO
FILEVERSION $nativeVersion
PRODUCTVERSION $nativeVersion
FILEOS 0x40004
FILETYPE 1
BEGIN
  BLOCK "StringFileInfo"
  BEGIN
    BLOCK "040904B0"
    BEGIN
      VALUE "CompanyName", "ZRMM"
      VALUE "FileDescription", "ZRMM Studio Setup Launcher"
      VALUE "FileVersion", "$Version.0"
      VALUE "ProductName", "ZRMM Studio"
      VALUE "ProductVersion", "$Version"
    END
  END
  BLOCK "VarFileInfo"
  BEGIN
    VALUE "Translation", 0x409, 1200
  END
END
"@ | Set-Content -LiteralPath $resource -Encoding utf8NoBOM
& $ZigPath rc /c65001 "/fo$nativeResource" $resource
if ($LASTEXITCODE -ne 0) { throw 'Native installer resources failed' }
$windowsHeaders = Join-Path (Split-Path -Parent $ZigPath) 'lib\libc\include\any-windows-any'
& $ZigPath cc -target x86-windows.win8-gnu -Os -s -nostdlib -fno-builtin '-Wl,--subsystem,windows' '-Wl,--entry,mainCRTStartup' -Wall -Wextra `
    -isystem $windowsHeaders -I $build (Join-Path $PSScriptRoot 'SetupLauncher.c') $nativeResource -o $installer `
    -lbcrypt -lshell32 -lshlwapi -ladvapi32 -luser32 -lkernel32
if ($LASTEXITCODE -ne 0) { throw 'Native installer launcher build failed' }
$originalTemp = $env:TEMP
$originalTmp = $env:TMP
try {
    $testTemp = Join-Path $build ('launcher-test-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $testTemp | Out-Null
    $env:TEMP = $env:TMP = $testTemp
    $process = Start-Process -FilePath $installer -ArgumentList '--diagnose','--quiet' -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode -ne 0) { throw "Native installer startup check failed ($($process.ExitCode)); see $testTemp" }
    $trace = [IO.File]::ReadAllText((Join-Path $testTemp 'ZRMM-Studio-Setup.log'))
    if (-not $trace.Contains('DIAGNOSE PASSED:') -or -not $trace.Contains('Managed entry reached')) { throw 'Native/managed startup trace incomplete' }
    'PASS: native x86 launcher, pre-CLR logging, x64 runtime and managed window startup'
} finally { $env:TEMP = $originalTemp; $env:TMP = $originalTmp }
& $PythonPath (Join-Path $PSScriptRoot 'test_launcher.py') $installer $managedInstaller $build
if ($LASTEXITCODE -ne 0) { throw 'Native PE/integrity regression failed; release was not signed' }
$sha = [Security.Cryptography.SHA256]::Create()
$stream = [IO.File]::OpenRead($installer)
$encoding = [Text.Encoding]::UTF8
try {
    $digest = $sha.ComputeHash($stream)
    $hex = [BitConverter]::ToString($digest).Replace('-', '').ToLowerInvariant()
    $signatureHash = $sha.ComputeHash($encoding.GetBytes(($Version,$filename,$hex -join [char]10)))
} finally { $stream.Dispose(); $sha.Dispose() }
$manifest = @{
    version = $Version
    filename = $filename
    sha256 = $hex
    signature = [Convert]::ToBase64String($rsa.SignHash($signatureHash, [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256')))
}
$manifest | ConvertTo-Json -Compress | Set-Content -LiteralPath (Join-Path $dist 'latest.json') -Encoding utf8NoBOM
$rsa.Dispose()
Get-Item -LiteralPath $installer
