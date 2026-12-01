<#
.SYNOPSIS
    Verifies that every file produced by "dotnet publish" for the client is packaged in the MSI.

.DESCRIPTION
    client/setup.wxs lists the installed files by hand. This check compares the publish output
    directory against the <File Source="$(var.SourceDir)\..."> entries of setup.wxs and fails when:
      - a published file is not listed in setup.wxs and is not in the allow-list below;
      - a file listed in setup.wxs is missing from the publish output.
    Paths are compared case-insensitively, as on Windows.

.EXAMPLE
    pwsh .github/scripts/check-msi-files.ps1 -PublishDir client/publish -WxsPath client/setup.wxs
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PublishDir,

    [string]$WxsPath = 'client/setup.wxs'
)

$ErrorActionPreference = 'Stop'

# Published files intentionally left out of the MSI (wildcards, relative to the publish directory,
# forward slashes). Keep this list short and justify every entry.
$excluded = @(
    # WebRtcVadSharp ships link/debug artifacts next to the native DLL; only the DLL is needed at runtime.
    'runtimes/win-x64/native/WebRtcVad.exp',
    'runtimes/win-x64/native/WebRtcVad.lib',
    'runtimes/win-x64/native/WebRtcVad.pdb',
    # The MSI targets x64 only (Platform="x64"); x86 native assets are never loaded.
    'runtimes/win-x86/*'
)

if (-not (Test-Path -LiteralPath $PublishDir -PathType Container)) {
    throw "Publish directory '$PublishDir' does not exist."
}
if (-not (Test-Path -LiteralPath $WxsPath -PathType Leaf)) {
    throw "WiX source '$WxsPath' does not exist."
}

function ConvertTo-RelativeKey([string]$path) {
    return ($path -replace '\\', '/').TrimStart('/').ToLowerInvariant()
}

[xml]$wxs = Get-Content -LiteralPath $WxsPath -Raw
$ns = New-Object System.Xml.XmlNamespaceManager($wxs.NameTable)
$ns.AddNamespace('wix', $wxs.DocumentElement.NamespaceURI)

$listed = @{}
foreach ($node in $wxs.SelectNodes('//wix:File', $ns)) {
    $source = $node.GetAttribute('Source')
    if ($source -notlike '$(var.SourceDir)*') {
        continue
    }
    $relative = $source.Substring('$(var.SourceDir)'.Length)
    $listed[(ConvertTo-RelativeKey $relative)] = $relative
}
if ($listed.Count -eq 0) {
    throw "No <File Source=`"`$(var.SourceDir)\...`"> entries found in '$WxsPath'."
}

$root = (Resolve-Path -LiteralPath $PublishDir).Path.TrimEnd('\', '/')
$published = @{}
foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
    $relative = $file.FullName.Substring($root.Length)
    $published[(ConvertTo-RelativeKey $relative)] = $relative
}

$excludedKeys = $excluded | ForEach-Object { $_.ToLowerInvariant() }
$missingFromMsi = @()
$allowed = @()
foreach ($key in ($published.Keys | Sort-Object)) {
    if ($listed.ContainsKey($key)) {
        continue
    }
    $isExcluded = $false
    foreach ($pattern in $excludedKeys) {
        if ($key -like $pattern) {
            $isExcluded = $true
            break
        }
    }
    if ($isExcluded) {
        $allowed += $key
    } else {
        $missingFromMsi += $key
    }
}

$missingFromPublish = @($listed.Keys | Where-Object { -not $published.ContainsKey($_) } | Sort-Object)

Write-Host "Files listed in $WxsPath : $($listed.Count)"
Write-Host "Files in publish output : $($published.Count)"
foreach ($key in $allowed) {
    Write-Host "  excluded by allow-list: $key"
}

$failed = $false
foreach ($key in $missingFromMsi) {
    Write-Host "::error file=$WxsPath::Published file '$key' is not packaged in the MSI. Add it to setup.wxs or to the allow-list in .github/scripts/check-msi-files.ps1."
    $failed = $true
}
foreach ($key in $missingFromPublish) {
    Write-Host "::error file=$WxsPath::File '$key' is listed in setup.wxs but missing from the publish output."
    $failed = $true
}

if ($failed) {
    exit 1
}
Write-Host 'MSI file list matches the publish output.'
