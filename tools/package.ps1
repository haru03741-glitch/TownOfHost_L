# 配布用の zip を作る。BepInEx とその周りは版を固定して取り、sha256 で照合する。
#   BepInEx 6.0.0-be.735 (win-x64)
#   Unity Doorstop 4.5.1 (Pietrodjaowjao/UnityDoorstop の fork 版の winhttp.dll) … Gurge44/EndlessHostRoles@c2e0b297e の packaging から
#   Il2CppInterop 1.5.3 … Pietrodjaowjao/Il2CppInterop@f1627d60 に tools/Il2CppInterop/il2cppinterop.patch を当ててビルドする
#     (global.json は SDK 8 を指すが、このスクリプトの場所から呼ぶので手元の SDK でビルドされる)
#   Il2CppInterop.Runtime.dll は tools/InteropWbPatch で write barrier を通すように書き換える
#   doorstop_config.ini は tools/package/doorstop_config.ini (GC_DISABLE_INCREMENTAL を置かない)
#   BepInEx/config/BepInEx.cfg は tools/package/BepInEx.cfg (interop の先読みを切る)
#   その後に tools/InteropPtrCachePatch で Il2CppObjectBase.Pointer を覚えるようにする (毎回 GC ハンドルから引かない)
#   BepInEx/patchers/TownOfHost_L.BootAccel.dll は tools/BootAccel を、展開した BepInEx/core に対してビルドする
#   BepInEx/TownOfHost_L.package.txt は目録。DLL だけを入れた環境は、これと中身を照らして BepInEx 一式を揃える (Modules/PackageSync.cs)。
#     リリースには、main.cs の PluginVersion と同じバージョンのタグ (v0.0.0) に、名前が TownOfHost_L で始まる zip として載せる
#
# 初回の起動を速くする (-InteropFrom):
#   BepInEx は初回の起動でゲームの中身から interop の DLL を作る (Unity の基本ライブラリのダウンロード・Cpp2IL・生成で数十秒〜数分)。
#   -InteropFrom に、同じ BepInEx (be.735) で一度起動したゲームのフォルダを渡すと、その BepInEx/interop と BepInEx/unity-libs を
#   zip に入れる。ゲームの GameAssembly.dll が同じなら BepInEx は作り直さずにそのまま使う (違えば今までどおり作り直す)。
#   Steam 版と Epic 版は GameAssembly.dll が違うので、それぞれのフォルダから別の zip を作る。
#
# 使い方: pwsh -NoProfile -File tools/package.ps1 -Dll build/TownOfHost_L.dll -Out build/TownOfHost_L.zip [-InteropFrom <Among Us のフォルダ>]
param(
    [Parameter(Mandatory)] [string] $Dll,
    [Parameter(Mandatory)] [string] $Out,
    [string] $InteropFrom = ''
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent

$bepinexUrl = 'https://builds.bepinex.dev/projects/bepinex_be/735/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.735%2B5fef357.zip'
$bepinexSha = 'badef8112853a00939a0df6ca143bc0a4e3dc02bd4d21b873302731bfa0e4df4'
$ehr = 'https://raw.githubusercontent.com/Gurge44/EndlessHostRoles/c2e0b297e5fccec8e0a47de2157beb701cc2ff73/packaging'
$parts = [ordered]@{
    'winhttp.dll'                             = @("$ehr/epic/winhttp.dll", 'd1ebba9d7412fbf89a34bea19f1c346fb536c1657ee8efa2309eb9a3a17ab878')
    'licenses/LGPL-2.1.txt'                   = @('https://raw.githubusercontent.com/BepInEx/BepInEx/5fef3570f212b2fb5fbe9c1d20487c13c2fa90cb/LICENSE', 'f2ceca48af033d8adf337a8f9453e633cfad10a1f8c9fec2e5ae55a2d8ffe952')
    'licenses/LGPL-3.0.txt'                   = @('https://raw.githubusercontent.com/BepInEx/Il2CppInterop/dbda1cb353b0f4253345dc45136d170b9e50a5a0/LICENSE', '5eecce16e59e24ddd9d3712012517a033f2cd0459ace22b43d5659d4624abff0')
}
$interopRepo = 'https://github.com/Pietrodjaowjao/Il2CppInterop.git'
$interopCommit = 'f1627d60efc218e4861bacc1239267f96f32ee2c'
$interopFiles = @('Il2CppInterop.Common.dll', 'Il2CppInterop.Common.xml', 'Il2CppInterop.Runtime.dll', 'Il2CppInterop.Runtime.xml', 'Il2CppInterop.Runtime.deps.json')

function Get-Verified([string] $url, [string] $sha, [string] $dest) {
    New-Item -ItemType Directory -Force (Split-Path $dest -Parent) | Out-Null
    Invoke-WebRequest -Uri $url -OutFile $dest
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $dest).Hash.ToLowerInvariant()
    if ($actual -ne $sha) { throw "sha256 mismatch: $url ($actual)" }
}

$work = Join-Path ([IO.Path]::GetTempPath()) "tohl-package-$([Guid]::NewGuid().ToString('N'))"
$stage = Join-Path $work 'stage'
try {
    New-Item -ItemType Directory -Force $stage | Out-Null

    $bepinexZip = Join-Path $work 'bepinex.zip'
    Get-Verified $bepinexUrl $bepinexSha $bepinexZip
    Expand-Archive -LiteralPath $bepinexZip -DestinationPath $stage

    foreach ($p in $parts.GetEnumerator()) {
        Get-Verified $p.Value[0] $p.Value[1] (Join-Path $stage $p.Key)
    }
    Set-Content -LiteralPath (Join-Path $stage '.doorstop_version') -Value '4.5.1' -NoNewline
    Copy-Item (Join-Path $PSScriptRoot 'package/doorstop_config.ini') (Join-Path $stage 'doorstop_config.ini') -Force
    # BepInEx.cfg は変えたい項目だけを置く。残りの項目は BepInEx が初回の起動で既定値を書き足す
    New-Item -ItemType Directory -Force (Join-Path $stage 'BepInEx/config') | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'package/BepInEx.cfg') (Join-Path $stage 'BepInEx/config/BepInEx.cfg') -Force
    Copy-Item (Join-Path $PSScriptRoot 'package/THIRD-PARTY-NOTICES.txt') (Join-Path $stage 'THIRD-PARTY-NOTICES.txt') -Force
    Copy-Item (Join-Path $repo 'LICENSE') (Join-Path $stage 'licenses/GPL-3.0.txt') -Force

    # Il2CppInterop は commit を固定して取り、パッチを当ててビルドする。改行はリポジトリの LF のまま取る (パッチが LF のため)
    $interopSrc = Join-Path $work 'il2cppinterop'
    git init -q $interopSrc
    git -C $interopSrc config core.autocrlf false
    git -C $interopSrc fetch -q --depth 1 $interopRepo $interopCommit
    if ($LASTEXITCODE -ne 0) { throw "fetching Il2CppInterop failed ($LASTEXITCODE)" }
    git -C $interopSrc checkout -q FETCH_HEAD
    if ($LASTEXITCODE -ne 0) { throw "checking out Il2CppInterop failed ($LASTEXITCODE)" }
    git -C $interopSrc apply (Join-Path $PSScriptRoot 'Il2CppInterop/il2cppinterop.patch')
    if ($LASTEXITCODE -ne 0) { throw "applying il2cppinterop.patch failed ($LASTEXITCODE)" }
    Push-Location $repo
    try {
        dotnet build (Join-Path $interopSrc 'Il2CppInterop.Runtime/Il2CppInterop.Runtime.csproj') -c Release -v:q -nologo -p:GeneratePackageOnBuild=false -p:ContinuousIntegrationBuild=true -p:SourceRevisionId=f1627d60.tohl
        if ($LASTEXITCODE -ne 0) { throw "Il2CppInterop build failed ($LASTEXITCODE)" }
    }
    finally { Pop-Location }
    $interopOut = Join-Path $interopSrc 'bin/Il2CppInterop.Runtime/net6.0'
    foreach ($f in $interopFiles) { Copy-Item (Join-Path $interopOut $f) (Join-Path $stage "BepInEx/core/$f") -Force }

    $runtime = Join-Path $stage 'BepInEx/core/Il2CppInterop.Runtime.dll'
    $patched = Join-Path $work 'Il2CppInterop.Runtime.dll'
    dotnet run --project (Join-Path $PSScriptRoot 'InteropWbPatch') -c Release -v:q -- $runtime $patched
    if ($LASTEXITCODE -ne 0) { throw "InteropWbPatch failed ($LASTEXITCODE)" }
    $cached = Join-Path $work 'Il2CppInterop.Runtime.ptrcache.dll'
    dotnet run --project (Join-Path $PSScriptRoot 'InteropPtrCachePatch') -c Release -v:q -- $patched $cached
    if ($LASTEXITCODE -ne 0) { throw "InteropPtrCachePatch failed ($LASTEXITCODE)" }
    Copy-Item $cached $runtime -Force

    if (Select-String -LiteralPath (Join-Path $stage 'doorstop_config.ini') -Pattern '^\s*GC_DISABLE_INCREMENTAL\s*=' -Quiet) {
        throw 'doorstop_config.ini must not set GC_DISABLE_INCREMENTAL'
    }

    $accelOut = Join-Path $work 'bootaccel'
    dotnet build (Join-Path $PSScriptRoot 'BootAccel/BootAccel.csproj') -c Release -v:q -nologo -o $accelOut "-p:BepInExCore=$(Join-Path $stage 'BepInEx/core')"
    if ($LASTEXITCODE -ne 0) { throw "BootAccel build failed ($LASTEXITCODE)" }
    New-Item -ItemType Directory -Force (Join-Path $stage 'BepInEx/patchers') | Out-Null
    Copy-Item (Join-Path $accelOut 'TownOfHost_L.BootAccel.dll') (Join-Path $stage 'BepInEx/patchers/TownOfHost_L.BootAccel.dll') -Force

    Copy-Item $Dll (Join-Path $stage 'BepInEx/plugins/TownOfHost_L.dll') -Force

    # 目録: バージョン・BepInEx.cfg の値・各ファイルの sha256。plugins と config は入れない (DLL は自分で更新し、設定は値だけを合わせる)
    if ((Get-Content (Join-Path $repo 'main.cs') -Raw) -notmatch 'const string PluginVersion = "([^"]+)"') { throw 'PluginVersion not found in main.cs' }
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add("version=$($Matches[1])")
    $section = ''
    foreach ($line in Get-Content (Join-Path $PSScriptRoot 'package/BepInEx.cfg')) {
        if ($line -match '^\s*\[(.+)\]\s*$') { $section = $Matches[1] }
        elseif ($line -match '^\s*([^#=\s][^=]*?)\s*=\s*(.*?)\s*$') { $lines.Add("config $section|$($Matches[1])=$($Matches[2])") }
    }
    foreach ($file in Get-ChildItem $stage -Recurse -File -Force | Sort-Object FullName) {
        $rel = [IO.Path]::GetRelativePath($stage, $file.FullName).Replace([char]92, [char]47)
        if ($rel -like 'BepInEx/plugins/*' -or $rel -like 'BepInEx/config/*') { continue }
        $lines.Add("$((Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()) $rel")
    }
    [IO.File]::WriteAllText((Join-Path $stage 'BepInEx/TownOfHost_L.package.txt'), ($lines -join "`n") + "`n")

    # interop と unity-libs はゲームごとに違うので、目録を作った後に入れる
    if ($InteropFrom) {
        $srcInterop = Join-Path $InteropFrom 'BepInEx/interop'
        $srcLibs = Join-Path $InteropFrom 'BepInEx/unity-libs'
        if (-not (Test-Path (Join-Path $srcInterop 'assembly-hash.txt'))) { throw "no generated interop in $InteropFrom (start the game once with BepInEx be.735)" }
        if (-not (Test-Path $srcLibs)) { throw "no BepInEx/unity-libs in $InteropFrom" }
        # 作った BepInEx の版が同じでないと、使われずに作り直しになる
        $srcLog = Join-Path $InteropFrom 'BepInEx/LogOutput.log'
        if ((Test-Path $srcLog) -and -not (Select-String -LiteralPath $srcLog -Pattern '6\.0\.0-be\.735' -Quiet)) { throw "$InteropFrom does not run BepInEx 6.0.0-be.735" }
        Copy-Item $srcInterop (Join-Path $stage 'BepInEx/interop') -Recurse -Force
        Copy-Item $srcLibs (Join-Path $stage 'BepInEx/unity-libs') -Recurse -Force
        Write-Host "prebuilt interop: $InteropFrom (hash $(Get-Content (Join-Path $srcInterop 'assembly-hash.txt')))"
    }

    if (Test-Path $Out) { Remove-Item $Out -Force }
    New-Item -ItemType Directory -Force (Split-Path ([IO.Path]::GetFullPath($Out)) -Parent) | Out-Null
    # Compress-Archive は Linux で . で始まる .doorstop_version を拾えないので、.NET の ZipFile で固める
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, [IO.Path]::GetFullPath($Out))
    Write-Host "packaged: $Out"
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
