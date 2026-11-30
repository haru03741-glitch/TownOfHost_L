<#
.SYNOPSIS
    翻訳ファイル (Resources/Lang/*.jsonc) の崩れと、コードから引いているのに無いキーを見つける。

.DESCRIPTION
    読み込みはゲームと同じ Modules/LangFile.cs を使う。次の物を失敗として扱う。
      1. 読めないファイル、知らない言語のファイル名
      2. 同じキーが 2 つ以上ある
      3. ja_JP (キーの一覧を兼ねる) に無いキーが、ほかの言語にある
      4. 訳に、日本語に無い {0} や、閉じていない {0 がある → 表示する時に例外になる
      5. GetString("キー") / HasString("キー") のキーが無い → 画面に <INVALID:キー> が出る
      6. 並びや形が決まりと違う (./tools/lang.ps1 format で直る)
    5 は文字列リテラルで書かれたキーだけを見る。Enum や変数から作るキーは静的に分からないので見ない。
    英語の抜け、日本語にある {0} やタグの抜けは数だけを出す。-Detail で一覧になる。
#>
param([switch]$Detail)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $root 'Resources/Lang'
if (-not ('TownOfHostL.Modules.LangFile' -as [type])) { Add-Type -Path (Join-Path $root 'Modules/LangFile.cs') }
$master = [TownOfHostL.Modules.LangFile]::Master
$codes = [TownOfHostL.Modules.LangFile]::Languages | ForEach-Object { $_.Item1 }

$problems = [System.Collections.Generic.List[string]]::new()
$notes = [System.Collections.Generic.List[string]]::new()
$langs = [ordered]@{}
$texts = @{}
foreach ($f in Get-ChildItem $dir -File | Sort-Object Name) {
    if ($f.Extension -cne '.jsonc' -or $f.BaseName -cnotin $codes) { $problems.Add("Resources/Lang/$($f.Name): 知らない言語の名前 (使える名前: $($codes -join ' '))"); continue }
    try {
        $texts[$f.BaseName] = [IO.File]::ReadAllText($f.FullName)
        $langs[$f.BaseName] = [TownOfHostL.Modules.LangFile]::Parse($texts[$f.BaseName])
    }
    catch { $problems.Add("Resources/Lang/$($f.Name) の $($_.Exception.GetBaseException().Message)") }
}
$keys = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$holder = [regex]'\{(\d+)[^{}]*\}'
$tag = [regex]'</?(color|size|b|i|u|s|align|mark|cspace)\b'
function Get-Holders([string]$s) { , [System.Collections.Generic.HashSet[string]]::new([string[]]@($holder.Matches($s) | ForEach-Object { $_.Groups[1].Value })) }

if ($langs.Contains($master)) {
    $source = $langs[$master]
    foreach ($e in $source.Entries) { if (-not $keys.Add($e.Key)) { $problems.Add("$master.jsonc:$($e.Line): '$($e.Key)' が 2 回以上ある") } }
    $sourceMap = $source.ToMap()
    foreach ($code in $langs.Keys) {
        $file = $langs[$code]
        if ($code -cne $master) {
            $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            foreach ($e in $file.Entries) {
                if (-not $seen.Add($e.Key)) { $problems.Add("$code.jsonc:$($e.Line): '$($e.Key)' が 2 回以上ある"); continue }
                if (-not $keys.Contains($e.Key)) { $problems.Add("$code.jsonc:$($e.Line): '$($e.Key)' が $master.jsonc に無い"); continue }
                $from = $sourceMap[$e.Key].Value
                if (-not $from -or -not $e.Value) { continue }
                $want = Get-Holders $from
                if ($want.Count -gt 0) {
                    $have = Get-Holders $e.Value
                    foreach ($n in $have) { if (-not $want.Contains($n)) { $problems.Add("$code.jsonc:$($e.Line): '$($e.Key)' の {$n} が日本語に無い") } }
                    foreach ($n in $want) { if (-not $have.Contains($n)) { $notes.Add("$code.jsonc:$($e.Line): '$($e.Key)' に {$n} が無い") } }
                    if ($holder.Replace($e.Value, '') -match '\{\d') { $problems.Add("$code.jsonc:$($e.Line): '$($e.Key)' の { が閉じていない") }
                }
                if ($tag.Count($from) -ne $tag.Count($e.Value)) { $notes.Add("$code.jsonc:$($e.Line): '$($e.Key)' のタグの数が日本語と違う") }
            }
        }
        $expected = $code -ceq $master ? $file.Write() : $file.Arrange($source).Write()
        if ($texts[$code].Replace("`r`n", "`n") -cne $expected) { $problems.Add("$code.jsonc: 並びか形が決まりと違う (./tools/lang.ps1 format で直る)") }
    }
    if ($langs.Contains('en_US')) {
        $en = $langs['en_US'].ToMap()
        foreach ($e in $source.Entries) { if ($e.Value -and -not $en.ContainsKey($e.Key)) { $notes.Add("en_US.jsonc: '$($e.Key)' の英語が無い") } }
    }
}
else { $problems.Add("Resources/Lang/$master.jsonc が無い") }

# コード中の文字列リテラルのキー
$files = Get-ChildItem -Path $root -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj|\.vs)[\\/]' }
$literal = [regex]'\b(?:GetString|HasString)\(\s*"((?:[^"\\]|\\.)*)"\s*[,)]'
$checked = 0
foreach ($f in $files) {
    $rel = [System.IO.Path]::GetRelativePath($root, $f.FullName) -replace '\\', '/'
    $fileLines = [System.IO.File]::ReadAllLines($f.FullName, [System.Text.Encoding]::UTF8)
    for ($n = 0; $n -lt $fileLines.Count; $n++) {
        $code = $fileLines[$n]
        $comment = $code.IndexOf('//')
        foreach ($m in $literal.Matches($code)) {
            if ($comment -ge 0 -and $m.Index -gt $comment) { continue }
            $key = $m.Groups[1].Value
            $checked++
            if (-not $keys.Contains($key)) { $problems.Add("${rel}:$($n + 1): '$key' が翻訳ファイルに無い") }
        }
    }
}

Write-Host "翻訳のキー: $($keys.Count) 個 / 言語: $($langs.Count) / コードから引いているキー (文字列リテラル): $checked 箇所 / 見直すとよい訳: $($notes.Count) 個 (-Detail で一覧)"
if ($Detail) { $notes | ForEach-Object { Write-Host "  $_" } }
if ($problems.Count -gt 0) {
    Write-Host ''
    Write-Host "問題が $($problems.Count) 件あります:" -ForegroundColor Red
    $problems | ForEach-Object { Write-Host "  $_" }
    exit 1
}
Write-Host '問題はありません。' -ForegroundColor Green
