# Builds Cardinal: .\build.ps1 [build|test|publish|release|run|natives] [args for run or test]
#   build     debug build of the solution
#   test      runs the tests; the ones that read the game use Cardinal's saved settings, or CARDINAL_TEST_SETTINGS
#   publish   single self-contained Cardinal.exe in cardinal\publish
#   release   publish, then the Nexus zips (Cardinal, Cardinal Mappings, Cardinal's Errand) and their SHA-256 in cardinal\release
#   run       build, then run Cardinal with the remaining arguments
#   natives   CUE4Parse-Natives.dll in tools\natives, from the CUE4Parse commit Cardinal's package was built from
# The SDK and every cache live under CARDINAL_TOOLS (default D:\dev-tools) and temp files under CARDINAL_SCRATCH
# (default obj\scratch here), so nothing sneaks into the user profile.
param(
    [ValidateSet('build', 'test', 'publish', 'release', 'run', 'natives')]
    [string]$Command = 'build',
    [Parameter(ValueFromRemainingArguments)]
    [string[]]$Arguments
)
$ErrorActionPreference = 'Stop'

$tools = if ($env:CARDINAL_TOOLS) { $env:CARDINAL_TOOLS } else { 'D:\dev-tools' }
$scratch = if ($env:CARDINAL_SCRATCH) { $env:CARDINAL_SCRATCH } else { "$PSScriptRoot\obj\scratch" }
New-Item -ItemType Directory -Force $scratch | Out-Null

$env:DOTNET_ROOT = "$tools\dotnet"
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_CLI_HOME = "$tools\dotnet-home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_NOLOGO = '1'
$env:NUGET_PACKAGES = "$tools\nuget"
$env:NUGET_HTTP_CACHE_PATH = "$tools\nuget-http"
$env:NUGET_PLUGINS_CACHE_PATH = "$tools\nuget-plugins"
$env:NUGET_SCRATCH = "$scratch\nuget-scratch"
$env:TMP = $scratch
$env:TEMP = $scratch

$dotnet = "$tools\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    throw "No .NET SDK at $dotnet. Install the .NET 10 SDK there with dotnet-install.ps1 -Channel 10.0 -InstallDir $tools\dotnet, or set CARDINAL_TOOLS."
}

$app = "$PSScriptRoot\src\Cardinal\Cardinal.csproj"
$out = "$PSScriptRoot\publish"

function Publish {
    # Publishing over an old single-file publish quietly loses WPF's native DLLs. Clean slate, every time.
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    & $dotnet publish $app -c Release -o $out -v q -nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if (-not (Test-Path "$out\retoc.exe")) { Write-Warning 'retoc.exe was not found (tools\retoc, or set RetocExe), so this build cannot make mods.' }
    if (-not (Test-Path "$out\repak.exe")) { Write-Warning 'repak.exe was not found (tools\repak, or set RepakExe), so this build cannot make text mods.' }
    if (-not (Test-Path "$out\CUE4Parse-Natives.dll")) { Write-Warning 'CUE4Parse-Natives.dll was not found (.\build.ps1 natives, or set NativesDll), so this build cannot read animations.' }
    if (-not (Test-Path "$out\vgmstream\vgmstream-cli.exe")) { Write-Warning 'vgmstream was not found (tools\vgmstream, or set VgmstreamDir), so this build cannot decode voices.' }
    # retoc drops Oodle right beside itself whenever it runs. A copy left over from testing must never, ever ship.
    Get-ChildItem $out -Filter 'oo2core*.dll' | Remove-Item
    New-Item -ItemType Directory -Force "$out\licenses" | Out-Null
    Copy-Item "$PSScriptRoot\README.md", "$PSScriptRoot\Read me.txt", "$PSScriptRoot\THIRD_PARTY_NOTICES.md" $out
    Copy-Item "$PSScriptRoot\licenses\*" "$out\licenses"
    Copy-Item "$tools\dotnet\LICENSE.txt" "$out\licenses\dotnet-LICENSE.txt"
    Copy-Item "$tools\dotnet\ThirdPartyNotices.txt" "$out\licenses\dotnet-ThirdPartyNotices.txt"
    if (Test-Path "$PSScriptRoot\..\LICENSE") { Copy-Item "$PSScriptRoot\..\LICENSE" $out }
    else { Write-Warning 'No LICENSE at the repo root yet; add it before releasing.' }
}

# One folder per zip: players unzip Cardinal wherever they like and drop the Lua mods straight into ue4ss\Mods.
function Release {
    Publish
    foreach ($required in 'retoc.exe', 'repak.exe', 'CUE4Parse-Natives.dll', 'vgmstream\vgmstream-cli.exe', 'LICENSE') {
        if (-not (Test-Path "$out\$required")) { throw "A release needs $required in $out." }
    }
    if ($bad = Get-ChildItem $out -Recurse -File | Where-Object { $_.Extension -in '.usmap', '.pdb', '.locres', '.uasset', '.utoc', '.ucas' -or $_.Name -like 'oo2core*' }) {
        throw "Game files, mappings, Oodle or debug files must never ship: $($bad.Name -join ', ')"
    }

    $version = (Select-Xml -Path $app -XPath '//Version').Node.InnerText
    $release = "$PSScriptRoot\release"
    $stage = "$scratch\release"
    foreach ($folder in $release, $stage) {
        if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
        New-Item -ItemType Directory $folder | Out-Null
    }
    Copy-Item $out "$stage\Cardinal" -Recurse

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    # Windows PowerShell's zip writer loves backslashes in entry names, and every other extractor hates them.
    [AppContext]::SetSwitch('Switch.System.IO.Compression.ZipFile.UseBackslash', $false)
    $zip = "$release\Cardinal-$version.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory("$stage\Cardinal", $zip, 'Optimal', $true)
    # Packed like every other Lua mod, so they bring their shared scripts along for the ride.
    $mappings = & "$PSScriptRoot\..\dev.ps1" pack CardinalMappings $version $release
    $errand = & "$PSScriptRoot\..\dev.ps1" pack CardinalsErrand $version $release
    $files = @("$out\Cardinal.exe", $zip, $mappings, $errand)
    $hashes = $files | ForEach-Object { "$((Get-FileHash $_ -Algorithm SHA256).Hash)  $(Split-Path $_ -Leaf)" }
    $hashes | Set-Content "$release\SHA256.txt" -Encoding Ascii
    $hashes
}

# CUE4Parse decodes the game's ACL-compressed animation through its own little C++ library, which its NuGet
# package doesn't carry. I build it from the exact commit the package came from, with Zig's clang, so neither
# Visual Studio's C++ tools nor a Windows SDK are needed. Oodle stays out: Cardinal fetches that on its own.
function Natives {
    $zig = "$tools\zig\zig.exe"
    if (-not (Test-Path $zig)) { throw "No Zig at $zig. Unzip a release from ziglang.org/download there, or set CARDINAL_TOOLS." }
    $core = "$PSScriptRoot\src\Cardinal.Core\Cardinal.Core.csproj"
    $version = (Select-Xml -Path $core -XPath "//PackageReference[@Include='CUE4Parse']").Node.Version
    & $dotnet restore $core -v q -nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $commit = (Select-Xml -Path "$env:NUGET_PACKAGES\cue4parse\$version\cue4parse.nuspec" -XPath '//*[local-name()="repository"]').Node.commit

    $src = "$scratch\CUE4Parse"
    if (-not (Test-Path "$src\.git")) { git clone -q --filter=blob:none https://github.com/FabianFG/CUE4Parse.git $src }
    git -C $src fetch -q origin $commit
    git -C $src checkout -q $commit
    git -C $src submodule update -q --init --recursive CUE4Parse-Natives/ACL/external/acl
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $natives = "$src\CUE4Parse-Natives"
    $acl = "$natives\ACL\external\acl"
    $target = "$PSScriptRoot\..\tools\natives"
    New-Item -ItemType Directory -Force $target | Out-Null
    $env:ZIG_GLOBAL_CACHE_DIR = $env:ZIG_LOCAL_CACHE_DIR = "$scratch\zig-cache"
    # Newer clang balks at a template keyword ACL's 2023 headers use, which MSVC has always shrugged at. Same code either way.
    & $zig c++ -target x86_64-windows-gnu -shared -O2 -std=c++11 -DWIN_EXPORT -DWITH_ACL `
        -Wno-missing-template-arg-list-after-template-kw `
        -I"$natives\common" -I"$acl\includes" -I"$acl\external\rtm\includes" `
        "$natives\ACL\ACL.cpp" "$natives\Features.cpp" -o "$target\CUE4Parse-Natives.dll"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    "CUE4Parse-Natives.dll from CUE4Parse $version ($commit) in $target"
}

switch ($Command) {
    'build' { & $dotnet build "$PSScriptRoot\Cardinal.slnx" -v q -nologo }
    'test' { & $dotnet run --project "$PSScriptRoot\tests\Cardinal.Tests\Cardinal.Tests.csproj" -v q -- @Arguments }
    'publish' { Publish }
    'release' { Release }
    'natives' { Natives }
    'run' {
        & $dotnet build $app -v q -nologo
        if ($LASTEXITCODE -eq 0) { & "$PSScriptRoot\src\Cardinal\bin\Debug\net10.0-windows\win-x64\Cardinal.exe" @Arguments }
    }
}
exit $LASTEXITCODE
