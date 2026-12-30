<#
.SYNOPSIS
	Tests Vocal Player and builds the installer and the portable version into dist\.
.DESCRIPTION
	Needs the .NET SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup). The first run downloads the speech
	engine and the Romanian voice; they are never taken from this computer's own Vocal Player folder.
	Nothing is uploaded.
.PARAMETER SkipTests
	Only for repeated packaging of code that has already been tested.
#>
[CmdletBinding()]
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src\VocalPlayer\VocalPlayer.csproj'
$installer = Join-Path $root 'installer'
$dist = Join-Path $root 'dist'
$app = Join-Path $root 'artifacts\package\VocalPlayer'

function Invoke-Tool([string]$Program) {
	& $Program @args
	if ($LASTEXITCODE -ne 0) { throw "$Program failed with exit code $LASTEXITCODE." }
}

$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe" |
	Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is missing. Install it with: winget install JRSoftware.InnoSetup' }

if (-not $SkipTests) {
	Write-Host 'Testing'
	Push-Location $root
	try { Invoke-Tool dotnet test } finally { Pop-Location }
}

# The folder is named after the download script, so new versions there are never missed.
$tts = Join-Path $root ('artifacts\tts-' + (Get-FileHash (Join-Path $PSScriptRoot 'get-tts.ps1')).Hash.Substring(0, 8))
if (-not (Test-Path "$tts\python")) { & (Join-Path $PSScriptRoot 'get-tts.ps1') -Destination $tts }

Write-Host 'Publishing'
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
# PathMap keeps this computer's folder names out of the program.
Invoke-Tool dotnet publish $project -c Release -r win-x64 --self-contained -o $app "-p:DebugType=none" "-p:PathMap=$root=/src" --nologo -v quiet

Copy-Item $tts "$app\tts" -Recurse
$packages = "$app\tts\python\Lib\site-packages"
Get-ChildItem $packages -Recurse -Directory | Where-Object { $_.Name -in 'tests', '__pycache__' } | Sort-Object { $_.FullName.Length } -Descending | Remove-Item -Recurse -Force
Get-ChildItem $app -Recurse -File -Filter *.lib | Remove-Item # only for linking C programs
# Compiled now, because the player never writes into its own folder. "unchecked" makes it independent of file dates.
Invoke-Tool "$app\tts\python\python.exe" -m compileall -q --invalidation-mode unchecked-hash -s $app $packages

$licenses = Join-Path $app 'licenses'
$null = New-Item -ItemType Directory $licenses
Copy-Item "$installer\licenses\*" $licenses
Copy-Item "$root\LICENSE" "$licenses\LICENSE.txt"
Copy-Item (Get-ChildItem $packages -Recurse -Filter COPYING | Where-Object { $_.FullName -like '*piper_tts*licenses*' } | Select-Object -First 1).FullName "$licenses\GPL-3.0.txt"
$dotnet = Split-Path (Get-Command dotnet).Source
Copy-Item "$dotnet\LICENSE.txt" "$licenses\dotnet-LICENSE.txt"
Copy-Item "$dotnet\ThirdPartyNotices.txt" "$licenses\dotnet-ThirdPartyNotices.txt"
Copy-Item "$installer\readme.txt" "$app\Citeste-ma - Read me.txt"

# LibVLC's list of its plugins, without which the first start takes about twice as long. In a process of its own,
# because a loaded library stays locked, and in Windows PowerShell, because the one from the Store ignores PATH here.
$native = "$app\libvlc\win-x64"
$listPlugins = @"
`$ProgressPreference = 'SilentlyContinue'
`$env:PATH = '$($native.Replace("'", "''"));' + `$env:PATH
Add-Type -Namespace Package -Name Vlc -MemberDefinition '[System.Runtime.InteropServices.DllImport("libvlc.dll")] public static extern System.IntPtr libvlc_new(int count, string[] arguments);'
if ([Package.Vlc]::libvlc_new(2, @('--reset-plugins-cache', '--quiet')) -eq [IntPtr]::Zero) { exit 1 }
"@
Invoke-Tool "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -EncodedCommand ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($listPlugins)))

Write-Host 'Checking'
$voice = "$app\tts\voices\ro_RO-mihai-medium\ro_RO-mihai-medium.onnx"
$required = "$app\VocalPlayer.exe", "$app\coreclr.dll", "$app\ro\VocalPlayer.resources.dll", "$app\libvlc\win-x64\libvlc.dll", "$app\libvlc\win-x64\plugins\plugins.dat", "$app\Speech\piper_worker.py",
	"$app\tts\python\msvcp140.dll", "$app\tts\python\msvcp140_1.dll", $voice, "$voice.json", "$(Split-Path $voice)\MODEL_CARD"
$missing = $required | Where-Object { -not (Test-Path $_) }
if ($missing) { throw "Missing from the package: $missing" }
$unwanted = Get-ChildItem $app -Recurse -File | Where-Object { $_.Extension -in '.pdb', '.db', '.wav', '.mkv', '.lib' -or $_.Name -in 'settings.json', 'error.log', 'language.txt', 'portable.txt' -or $_.Name -like '*x264*' -or $_.Name -like 'VocalPlayer.Tests*' }
if ($unwanted) { throw "Must not be in the package: $($unwanted.FullName)" }
foreach ($file in 'msvcp140.dll', 'msvcp140_1.dll') {
	$signature = Get-AuthenticodeSignature "$app\tts\python\$file"
	if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike '*O=Microsoft Corporation*') { throw "$file is not signed by Microsoft." }
}
$answer = @('{"text": "Bun\u0103 ziua.", "length_scale": 1.0}' | & "$app\tts\python\python.exe" -B "$app\Speech\piper_worker.py" $voice)[0]
if ($answer -notmatch '"bytes": [1-9]\d{3,}') { throw "The packaged speech engine does not speak: $answer" }

$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$null = New-Item -ItemType Directory -Force $dist
$setup = Join-Path $dist 'VocalPlayer-Setup-win-x64.exe'
$portable = Join-Path $dist 'VocalPlayer-Portable-win-x64.zip'
$setup, $portable, "$dist\SHA256SUMS.txt" | Where-Object { Test-Path $_ } | Remove-Item

Write-Host 'Building the installer and the portable version'
$compiler = Start-Process $iscc -PassThru -NoNewWindow -RedirectStandardOutput "$root\artifacts\installer.log" -ArgumentList '/Q',
	"/DAppVersion=$version", "/DNumericVersion=$($version.Split('-')[0])", "`"/DSource=$app`"", "`"/DOutput=$dist`"", "`"$installer\VocalPlayer.iss`""
$null = $compiler.Handle # otherwise the exit code is lost
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app, $portable, 'Optimal', $true)
$zip = [IO.Compression.ZipFile]::Open($portable, 'Update')
try {
	# The only difference between both versions.
	$writer = New-Object IO.StreamWriter $zip.CreateEntry('VocalPlayer/portable.txt').Open()
	$writer.Write('Vocal Player keeps its data in the Data folder here because of this file. Do not delete it.')
	$writer.Dispose()
}
finally { $zip.Dispose() }

$compiler.WaitForExit()
if ($compiler.ExitCode -ne 0) { throw "Inno Setup failed. See $root\artifacts\installer.log" }

$sums = foreach ($file in $setup, $portable) { "$((Get-FileHash $file).Hash.ToLowerInvariant())  $(Split-Path $file -Leaf)" }
[IO.File]::WriteAllText("$dist\SHA256SUMS.txt", ($sums -join "`n") + "`n") # sha256sum rejects Windows line endings
Get-ChildItem $setup, $portable | ForEach-Object { Write-Host ('{0}  {1:N1} MB' -f $_.FullName, ($_.Length / 1MB)) }
$sums | Write-Host
