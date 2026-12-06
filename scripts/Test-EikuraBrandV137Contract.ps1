param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$version = '1.3.7'
$packageVersion = '1.3.7.0'

function Read-Text([string]$relativePath) {
    $path = Join-Path $repoRoot $relativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing Eikura $version acceptance file: $relativePath"
    }
    return [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
}

[xml]$project = Read-Text 'src/Eizo.App/Eizo.App.csproj'
[xml]$manifest = Read-Text 'src/Eizo.App/Package.appxmanifest'
$release = Get-Content -LiteralPath (Join-Path $repoRoot 'release/release.json') -Raw | ConvertFrom-Json

$projectVersion = @($project.Project.PropertyGroup | ForEach-Object Version | Where-Object { $_ })[0]
$assemblyVersion = @($project.Project.PropertyGroup | ForEach-Object AssemblyVersion | Where-Object { $_ })[0]
$fileVersion = @($project.Project.PropertyGroup | ForEach-Object FileVersion | Where-Object { $_ })[0]
$informationalVersion = @($project.Project.PropertyGroup | ForEach-Object InformationalVersion | Where-Object { $_ })[0]

if ($projectVersion -ne $version -or
    $assemblyVersion -ne $packageVersion -or
    $fileVersion -ne $packageVersion -or
    $informationalVersion -ne $version -or
    [string]$manifest.Package.Identity.Version -ne $packageVersion -or
    [string]$release.product.version -ne $version -or
    [string]$release.product.packageVersion -ne $packageVersion) {
    throw "Eikura version contract mismatch. Expected $version / $packageVersion."
}

if ([string]$manifest.Package.Identity.Name -cne 'Eizo' -or
    [string]$manifest.Package.Identity.Publisher -cne 'CN=AppPublisher') {
    throw 'The sideload package identity must remain Eizo / CN=AppPublisher for in-place upgrade compatibility.'
}

$renderer = Read-Text 'src/Eizo.App/Playback/SubtitleTextBlockRenderer.cs'
$player = Read-Text 'src/Eizo.App/Views/PlayerView.xaml.cs'
$playerXaml = Read-Text 'src/Eizo.App/Views/PlayerView.xaml'
$pictureInPicture = Read-Text 'src/Eizo.App/Views/PlayerView.PictureInPicture.cs'
$webDav = Read-Text 'src/Eizo.App/Models/WebDavCachedRandomAccessSource.cs'
$tests = Read-Text 'tests/Eizo.Subtitle.Tests/SubtitleTextParserTests.cs'

foreach ($required in @(
    'run.FontFamily',
    'run.FontSize',
    'run.Foreground',
    'run.FontWeight',
    'run.FontStyle',
    'run.TextDecorations',
    'IsSameCueSet',
    'Invalidate()')) {
    if (-not $renderer.Contains($required)) {
        throw "Subtitle renderer is missing style or cue-cache support: $required"
    }
}

foreach ($required in @(
    'candidate.Extension is not (" .ass" or ".ssa")',
    'AddExternalSubtitleAsync',
    '_primarySubtitleRenderedNatively',
    '_primarySubtitleRenderer.Render',
    '_secondarySubtitleRenderer.Render',
    'QueuePlaybackHistoryRecord',
    'await _historyRecordTask.ConfigureAwait(true)',
    'ApplySubtitleTypography',
    'ApplySubtitleHorizontalConstraints',
    'overlay.MaxWidth = Math.Max',
    'surfaceWidth - (horizontalMargin * 2d)',
    '_externalSubtitleAttachGate')) {
    if (-not $player.Contains($required)) {
        throw "Player subtitle / playback-performance contract is missing: $required"
    }
}

if (-not $playerXaml.Contains('FontSize="28"') -or
    -not $playerXaml.Contains('FontSize="24"')) {
    throw 'Default primary / secondary subtitle font sizes are not increased.'
}

if (-not $pictureInPicture.Contains('Math.Clamp(surfaceHeight * 0.04d, 12d, 18d)') -or
    -not $pictureInPicture.Contains('Math.Clamp(surfaceHeight * 0.035d, 11d, 16d)')) {
    throw 'Picture-in-picture subtitle typography is not using the updated readable sizes.'
}

$maintenanceGate = $webDav.IndexOf('if (Interlocked.Increment(', [StringComparison]::Ordinal)
$trimCall = $webDav.IndexOf('TrimGroupAsync(', [StringComparison]::Ordinal)
if (-not $webDav.Contains('GlobalMaintenanceWriteInterval') -or
    $maintenanceGate -lt 0 -or
    $trimCall -lt $maintenanceGate) {
    throw 'WebDAV cache trimming must be batched behind the block-write maintenance interval.'
}

foreach ($overlayName in @('PrimarySubtitleOverlay', 'SecondarySubtitleOverlay')) {
    if (-not $playerXaml.Contains("x:Name=`"$overlayName`"")) {
        throw "Missing subtitle overlay: $overlayName"
    }
}
if (-not $playerXaml.Contains('HorizontalAlignment="Center"')) {
    throw 'Subtitle overlays must be horizontally centered.'
}
if (-not $pictureInPicture.Contains('ApplySubtitleHorizontalConstraints')) {
    throw 'Picture-in-picture does not use the adaptive subtitle-width constraints.'
}

foreach ($required in @(
    'SrtPreservesInlineHtmlFormatting',
    'AssPreservesDeclaredStyleAndInlineOverrides')) {
    if (-not $tests.Contains($required)) {
        throw "Subtitle formatting regression coverage is missing: $required"
    }
}

foreach ($suffix in @('', '.ja', '.en')) {
    $relativePath = "docs/RELEASE-NOTES-v$version$suffix.md"
    $notes = Read-Text $relativePath
    if ($notes -notmatch "(?m)^# Eikura v$([regex]::Escape($version))\s*$") {
        throw "Release notes header does not match ${version}: $relativePath"
    }
}

Write-Host "Eikura subtitle / WebDAV acceptance PASS: $version / $packageVersion"
