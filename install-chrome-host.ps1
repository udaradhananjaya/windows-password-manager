param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[a-p]{32}$')]
    [string]$ExtensionId
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'native-host\NativeHost.csproj'
$destination = Join-Path $env:LOCALAPPDATA 'HelloAutofill\ChromeHost'
$sdk = Join-Path $env:LOCALAPPDATA 'HelloAutofillDotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $sdk)) { $sdk = 'dotnet' }
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$prebuilt = Join-Path $PSScriptRoot 'native-host\NativeHost.exe'
if (Test-Path -LiteralPath $prebuilt) {
    Copy-Item -LiteralPath $prebuilt -Destination (Join-Path $destination 'NativeHost.exe') -Force
} else {
    & $sdk publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $destination
    if ($LASTEXITCODE -ne 0) { throw 'Native host publish failed.' }
}
$manifestPath = Join-Path $destination 'manifest.json'
$manifest = @{ name = 'com.helloautofill.host'; description = 'Hello Autofill Chrome host'; path = (Join-Path $destination 'NativeHost.exe'); type = 'stdio'; allowed_origins = @("chrome-extension://$ExtensionId/") }
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
$key = 'HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.helloautofill.host'
New-Item -Path $key -Force | Out-Null
Set-Item -Path $key -Value $manifestPath
Write-Host 'Chrome native host registered for the specified extension.'
