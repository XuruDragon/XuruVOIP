<#
.SYNOPSIS
    Derives every version string used by the release from a single git tag.

.DESCRIPTION
    The tag is the only source of truth for the version. Accepted tags:
      v1.2.3, v1.2.3-RC1, v1.2.3-beta.2
    Outputs (written to $env:GITHUB_OUTPUT when set, always printed):
      tag         v1.2.3-RC1   validated tag
      semver      1.2.3-RC1    full label: client InformationalVersion, Go server version, update checks
      numeric     1.2.3        numeric part only
      numeric4    1.2.3.0      Windows 4-part version: MSI ProductVersion, assembly/file version, plugin manifest
      prerelease  true|false   whether the tag carries a prerelease label

.EXAMPLE
    pwsh .github/scripts/resolve-version.ps1 -Tag v1.2.3-RC1
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [AllowEmptyString()]
    [string]$Tag
)

$ErrorActionPreference = 'Stop'

# Same rule as ^v[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ but anchored with \A and \z:
# in .NET, "$" also matches before a trailing newline.
$pattern = '\Av(?<major>[0-9]+)\.(?<minor>[0-9]+)\.(?<patch>[0-9]+)(-(?<pre>[0-9A-Za-z.-]+))?\z'
if ($Tag -cnotmatch $pattern) {
    throw "Invalid release tag '$Tag'. Expected vMAJOR.MINOR.PATCH or vMAJOR.MINOR.PATCH-PRERELEASE (e.g. v1.2.3, v1.2.3-RC1)."
}

$major = [int64]$Matches['major']
$minor = [int64]$Matches['minor']
$patch = [int64]$Matches['patch']
$pre = $Matches['pre']

if ($pre) {
    foreach ($id in $pre.Split('.')) {
        if ($id -eq '') {
            throw "Invalid release tag '$Tag': empty prerelease identifier."
        }
    }
}

# Windows Installer ProductVersion limits: major and minor <= 255, build <= 65535.
if ($major -gt 255 -or $minor -gt 255 -or $patch -gt 65535) {
    throw "Version in tag '$Tag' exceeds Windows Installer limits (major/minor <= 255, patch <= 65535)."
}

$numeric = "$major.$minor.$patch"
$numeric4 = "$numeric.0"
$semver = if ($pre) { "$numeric-$pre" } else { $numeric }
$isPrerelease = if ($pre) { 'true' } else { 'false' }

$outputs = [ordered]@{
    tag        = $Tag
    semver     = $semver
    numeric    = $numeric
    numeric4   = $numeric4
    prerelease = $isPrerelease
}

foreach ($key in $outputs.Keys) {
    Write-Host "$key=$($outputs[$key])"
    if ($env:GITHUB_OUTPUT) {
        "$key=$($outputs[$key])" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    }
}
