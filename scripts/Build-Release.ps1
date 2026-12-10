param(
    [Parameter(Mandatory)]
    [ValidatePattern('^v?\d+\.\d+\.\d+$')]
    [string]$Version,

    [string]$OutputDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'publish')
)

$ErrorActionPreference = 'Stop'
$appVersion = $Version.TrimStart('v')
$tag = "v$appVersion"
$root = Split-Path $PSScriptRoot -Parent
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$guideProject = Join-Path $PSScriptRoot 'guide'
$buildDirectory = Join-Path $output "$tag-win-x64"
$guideName = "StickyEdge-$tag-user-guide-ko.pptx"
$guide = Join-Path $output $guideName
$archive = Join-Path $output "StickyEdge-$tag-win-x64.zip"

New-Item -ItemType Directory -Path $output -Force | Out-Null

& dotnet test (Join-Path $root 'StickyEdge.Tests') -c Release
if ($LASTEXITCODE -ne 0) { throw "StickyEdge tests failed ($LASTEXITCODE)." }

$publishArguments = @(
    'publish', (Join-Path $root 'StickyEdge'), '-c', 'Release', '-r', 'win-x64',
    '--self-contained', 'true', '-p:PublishSingleFile=true',
    '-p:EnableCompressionInSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=None', '-p:DebugSymbols=false', "-p:Version=$appVersion", '-p:StickyEdgeReleaseBuild=true', '-o', $buildDirectory
)
& dotnet @publishArguments
if ($LASTEXITCODE -ne 0) { throw "StickyEdge publish failed ($LASTEXITCODE)." }

& npm ci --prefix $guideProject --no-fund --no-audit
if ($LASTEXITCODE -ne 0) { throw "Guide dependencies failed to install ($LASTEXITCODE)." }
& node (Join-Path $guideProject 'generate.cjs') $tag $guide
if ($LASTEXITCODE -ne 0) { throw "Guide generation failed ($LASTEXITCODE)." }

$exe = Join-Path $buildDirectory 'StickyEdge.exe'
Compress-Archive -LiteralPath $exe, $guide -DestinationPath $archive -Force
Get-FileHash -Algorithm SHA256 -LiteralPath $archive, $guide
