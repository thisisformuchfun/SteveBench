[CmdletBinding()]
param(
    [switch]$FrameworkOnly,
    [string]$PackageCache
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $projectRoot 'src\SteveBenchmark.csproj'
$buildDir = Join-Path $projectRoot 'build'
$appDir = Join-Path $projectRoot 'app'
$shareDir = Join-Path $buildDir 'portable'
$common = @('-c', 'Release', '--nologo', '-p:Deterministic=true', '-p:DebugType=none', "-p:PathMap=$projectRoot=/_/SteveBench")
if ($PackageCache) {
    $common += "-p:RestorePackagesPath=$([IO.Path]::GetFullPath($PackageCache))"
}

function Invoke-BuildStep([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments[0]) exited with code $LASTEXITCODE." }
}

$framework = @('build', $projectFile) + $common + @('-t:Rebuild', '-o', $appDir, "-p:BaseIntermediateOutputPath=$buildDir/framework-obj/")
Invoke-BuildStep $framework
if ($FrameworkOnly) { return }

$portableProperties = @(
    '-r', 'win-x64', '-p:SelfContained=true',
    "-p:BaseIntermediateOutputPath=$buildDir/portable-obj/", "-p:BaseOutputPath=$buildDir/bin/",
    '-p:PublishSingleFile=true', '-p:EnableCompressionInSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true'
)
# WPF may retain a GeneratedInternalTypeHelper from an older XAML pass during incremental compilation.
# Clean the SDK-tracked outputs for this runtime before packaging the release.
Invoke-BuildStep (@('clean', $projectFile) + $common + $portableProperties + @('-v:quiet'))
$portable = @('publish', $projectFile) + $common + $portableProperties + @('-o', $shareDir)
Invoke-BuildStep $portable
$runtimeDir = Join-Path $projectRoot 'share'
[void](New-Item -ItemType Directory -Force -Path $runtimeDir)
$runtimeExe = Join-Path $runtimeDir 'SteveBenchmark.exe'
Copy-Item -LiteralPath (Join-Path $shareDir 'SteveBenchmark.exe') -Destination $runtimeExe -Force
Get-FileHash -Algorithm SHA256 -LiteralPath $runtimeExe | Format-List Hash
