<#
.SYNOPSIS
	Downloads the offline neural speech runtime and the Romanian voice, for development and for packaging.
.DESCRIPTION
	Downloads pinned, SHA-256 verified files into %LOCALAPPDATA%\VocalPlayer\tts (about 250 MB unpacked).
	Vocal Player itself never needs the network. Licenses are listed in .docs/ARCHITECTURE.md.
#>
[CmdletBinding()]
param([string]$Destination = (Join-Path $env:LOCALAPPDATA 'VocalPlayer\tts'))

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$pypi = 'https://files.pythonhosted.org/packages'
$voice = 'https://huggingface.co/rhasspy/piper-voices/resolve/b35e8d70c72a6e090b48d2886a80bce91d8a9593/ro/ro_RO/mihai/medium'
$files = @(
	@{ Url = 'https://www.python.org/ftp/python/3.14.11/python-3.14.11-embed-amd64.zip'; To = 'python'; Sha = '52b9775fe08eb7344068fb2ea161482cd78fdccbbe921603271cd60aaaec5964' }
	@{ Url = "$pypi/3e/01/8554117faaccb410c6010df0ab1f5e4ed0d754b1127a6d531b80cdfbb855/piper_tts-1.9.3-cp39-abi3-win_amd64.whl"; To = 'python\Lib\site-packages'; Sha = 'afa19c21053251dfbcacf803b8ec56c34c905a25b75b65e7a5216ac6d711bf7c' }
	@{ Url = "$pypi/da/50/bcc038601b4c044f07925ac11dc04e8ad4bbea87db9b4b3a2ac0823c6ddb/onnxruntime-1.32.0-cp314-cp314-win_amd64.whl"; To = 'python\Lib\site-packages'; Sha = '2b08ee990d00ab2ee129c5e039f7339963335a4d76f5bd22bfb4f896ae1cec0a' }
	@{ Url = "$pypi/48/1d/aeee1f52708337ff427aefb5b69e9eb32f78c03cae4bfdaa6c3740fe0d0a/numpy-2.6.0-cp314-cp314-win_amd64.whl"; To = 'python\Lib\site-packages'; Sha = '5b527e3b2b601d6c9cd38ff18bdc06c8a78f22d79f2c691044d0e21302c57774' }
	@{ Url = "$pypi/9a/70/875f4a23bfc4731703a5835487d0d2fb999031bd415e7d17c0ae615c18b7/pathvalidate-3.3.1-py3-none-any.whl"; To = 'python\Lib\site-packages'; Sha = '5263baab691f8e1af96092fa5137ee17df5bdfbd6cff1fcac4d6ef4bc2e1735f' }
	@{ Url = "$voice/ro_RO-mihai-medium.onnx"; To = 'voices\ro_RO-mihai-medium'; Sha = 'ac9e1be65c059279c53500f11e8c276657c7e48a2d33b733add35dbe75748e29' }
	@{ Url = "$voice/ro_RO-mihai-medium.onnx.json"; To = 'voices\ro_RO-mihai-medium'; Sha = '676076b40563fd494fca394265b0a90f9a984f2949b89ed3c83447917b3e8f3a' }
	@{ Url = "$voice/MODEL_CARD"; To = 'voices\ro_RO-mihai-medium'; Sha = '40fc63296c26be3d826390102a39e6e90b299b6431210c33a368338a3f9f2a8b' }
	# onnxruntime needs these two, and Windows itself does not include them.
	@{ Url = "$pypi/57/99/0571bb13baed5596b7b941254a51ed1bb70fa81e6f8d2bac25b104a84aa3/msvc_runtime-14.51.36231-cp314-cp314-win_amd64.whl"; To = 'python'; Sha = '55a017355394fa78f87dbab6967cf2131398671ca0a77f8c97dadfc6c6f3de38'
		Only = 'msvc_runtime-14.51.36231.data\data\msvcp140.dll', 'msvc_runtime-14.51.36231.data\data\msvcp140_1.dll' }
)

if (Test-Path (Join-Path $Destination 'python')) {
	Write-Host "Already installed in $Destination. Delete that folder to reinstall."
	return
}

# Assemble next to the destination and move into place last, so a failure never leaves a partial install.
$staging = "$Destination.partial-$PID"
$downloads = Join-Path $staging 'downloads'
$null = New-Item -ItemType Directory -Force $downloads
try {
	foreach ($file in $files) {
		$name = Split-Path $file.Url -Leaf
		$download = Join-Path $downloads $name
		Write-Host "Downloading $name"
		Invoke-WebRequest $file.Url -OutFile $download -UseBasicParsing
		if ((Get-FileHash $download -Algorithm SHA256).Hash -ne $file.Sha) { throw "Checksum mismatch: $name" }

		$target = Join-Path $staging $file.To
		$null = New-Item -ItemType Directory -Force $target
		if ($name -match '\.(zip|whl)$') {
			$zip = [IO.Path]::ChangeExtension($download, '.zip')
			if ($zip -ne $download) { Move-Item $download $zip }
			if ($file.Only) {
				$unpacked = Join-Path $downloads 'unpacked'
				Expand-Archive $zip $unpacked -Force
				$file.Only | ForEach-Object { Move-Item (Join-Path $unpacked $_) $target }
			}
			else { Expand-Archive $zip $target -Force }
		}
		else { Move-Item $download $target }
	}
	Set-Content (Join-Path $staging 'python\python314._pth') "python314.zip`r`n.`r`nLib/site-packages" -Encoding ascii
	Remove-Item $downloads -Recurse -Force
	$null = New-Item -ItemType Directory -Force $Destination
	Get-ChildItem $staging | Move-Item -Destination $Destination
	Write-Host "Installed in $Destination"
}
finally {
	if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
}
