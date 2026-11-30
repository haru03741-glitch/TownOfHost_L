<#
.SYNOPSIS
    翻訳ファイル (Resources/Lang/<言語>.jsonc) を扱う道具。PowerShell 7 で動かす。

.DESCRIPTION
    ./tools/lang.ps1 status                     言語ごとの訳した数
    ./tools/lang.ps1 find <文字>                キーか訳に <文字> を含む物を、全部の言語で並べる
    ./tools/lang.ps1 set <キー> -Ja <日本語> -En <英語> [-After <キー>]
                                                訳を足す・変える (改行は \n と書く)
    ./tools/lang.ps1 rename <キー> <新しいキー>  全部の言語でキーの名前を変える
    ./tools/lang.ps1 remove <キー>              全部の言語からキーを消す
    ./tools/lang.ps1 todo <言語> [出力先]        まだ訳していない物だけのファイルを作る (元の日本語と英語が添えてある)
    ./tools/lang.ps1 merge <言語> <ファイル>     todo を埋めた物や、ゲームの Language フォルダで直した物を取り込む
    ./tools/lang.ps1 new <言語>                 新しい言語のファイルを作る (コードの変更は要らない)
    ./tools/lang.ps1 import <CSV> [-Base <CSV>] [-Overwrite]
                                                以前の string.csv の形の行を取り込む。普段は無いキーと空の訳だけを足す。
                                                -Base を渡すと、Base から変わった訳も取り込む
    ./tools/lang.ps1 format                     全部のファイルを決まった並びと形に整える

    キーの並びと見出しは ja_JP.jsonc に合わせる。手で直した後は format をかける。
#>
param(
    [Parameter(Position = 0)][ValidateSet('status', 'find', 'set', 'rename', 'remove', 'todo', 'merge', 'new', 'import', 'format')]
    [string]$Command = 'status',
    [Parameter(Position = 1)][string]$A,
    [Parameter(Position = 2)][string]$B,
    [string]$Ja, [string]$En, [string]$After, [string]$Base,
    [switch]$Overwrite
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $root 'Resources/Lang'
if (-not ('TownOfHostL.Modules.LangFile' -as [type])) { Add-Type -Path (Join-Path $root 'Modules/LangFile.cs') }
$master = [TownOfHostL.Modules.LangFile]::Master
$codes = [TownOfHostL.Modules.LangFile]::Languages | ForEach-Object { $_.Item1 }

function Read-Lang([string]$path) {
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path)
    try { [TownOfHostL.Modules.LangFile]::Parse([IO.File]::ReadAllText($path)) }
    catch { throw "$(Split-Path -Leaf $path) の $($_.Exception.GetBaseException().Message)" }
}
function Get-Key([string]$key) { if (-not $key) { throw 'キーを書いてください' }; $key }
function Get-Code([string]$code) {
    if ($code -cnotin $codes) { throw "言語は次のどれかです: $($codes -join ' ')" }
    $code
}
$langs = [ordered]@{}
foreach ($f in Get-ChildItem $dir -Filter *.jsonc | Sort-Object Name) { $langs[$f.BaseName] = Read-Lang $f.FullName }
$src = $langs[$master]
# 言語 → キー → 行
$index = @{}
foreach ($code in $langs.Keys) { $index[$code] = $langs[$code].ToMap() }
$keys = [Collections.Generic.HashSet[string]]::new([string[]]@($src.Entries.Key))

function Save-Langs {
    # ja に無いキーを黙って落とさない
    $known = [Collections.Generic.HashSet[string]]::new([string[]]@($src.Entries.Key))
    foreach ($code in $langs.Keys) {
        $extra = @($langs[$code].Entries | Where-Object { -not $known.Contains($_.Key) })
        if ($extra) { throw "$code.jsonc に、$master.jsonc に無いキーがあります ($($extra[0].Line) 行目 '$($extra[0].Key)' ほか $($extra.Count) 個)。何も書き換えていません" }
        $dup = @($langs[$code].Entries | Group-Object Key -CaseSensitive | Where-Object Count -gt 1)
        if ($dup) { throw "$code.jsonc に '$($dup[0].Name)' が 2 回以上あります。何も書き換えていません" }
    }
    foreach ($code in $langs.Keys) {
        $file = $code -ceq $master ? $src : $langs[$code].Arrange($src)
        $path = Join-Path $dir "$code.jsonc"
        $text = $file.Write()
        if (-not (Test-Path $path) -or [IO.File]::ReadAllText($path) -cne $text) {
            [IO.File]::WriteAllText($path, $text)
            Write-Host "書きました: Resources/Lang/$code.jsonc"
        }
    }
}
function New-Entry([string]$key, [string]$value) {
    $e = [TownOfHostL.Modules.LangFile+Entry]::new()
    $e.Key = $key; $e.Value = $value
    $e
}
# 訳を入れる。空なら行を消す (元になる言語の行は、キーの一覧を兼ねるので残す)
function Set-Text([string]$code, [string]$key, [string]$value) {
    $file = $langs[$code]
    $e = $null
    if ($index[$code].TryGetValue($key, [ref]$e)) { $e.Value = $value; return }
    $e = New-Entry $key $value
    $file.Entries.Add($e)
    $index[$code][$key] = $e
}
function Add-Key([string]$key, [string]$value, [string]$after) {
    $at = $src.Entries.Count
    if ($after) {
        $i = $src.Entries.FindIndex({ param($x) $x.Key -ceq $after })
        if ($i -lt 0) { throw "'$after' がありません" }
        $at = $i + 1
    }
    $e = New-Entry $key $value
    $src.Entries.Insert($at, $e)
    $index[$master][$key] = $e
    [void]$keys.Add($key)
}
function Expand-Text([string]$text) { $text.Replace('\n', "`n").Replace('\r', "`r") }

switch ($Command) {
    'status' {
        $total = @($src.Entries | Where-Object { $_.Value }).Count
        foreach ($code in $langs.Keys) {
            $n = @($langs[$code].Entries | Where-Object { $_.Value }).Count
            '{0,-7} {1,6} / {2}  ({3:p1})' -f $code, $n, $total, ($n / $total)
        }
    }
    'find' {
        if (-not $A) { throw '探す文字を書いてください' }
        $maps = [ordered]@{}
        foreach ($code in $langs.Keys) { $maps[$code] = $langs[$code].ToMap() }
        foreach ($e in $src.Entries) {
            $hit = $e.Key.Contains($A, 'OrdinalIgnoreCase')
            foreach ($m in $maps.Values) { if ($hit) { break }; $hit = $m.ContainsKey($e.Key) -and $m[$e.Key].Value.Contains($A, 'OrdinalIgnoreCase') }
            if (-not $hit) { continue }
            Write-Host $e.Key -ForegroundColor Cyan
            foreach ($code in $maps.Keys) {
                if ($maps[$code].ContainsKey($e.Key)) { "  {0}:{1,-6} {2}" -f $code, $maps[$code][$e.Key].Line, $maps[$code][$e.Key].Value.Replace("`n", '\n') }
            }
        }
    }
    'set' {
        $key = Get-Key $A
        if (-not $keys.Contains($key)) {
            if (-not $Ja -or -not $En) { throw '新しいキーには -Ja と -En の両方が要ります' }
            Add-Key $key '' $After
        }
        if ($PSBoundParameters.ContainsKey('Ja')) { Set-Text $master $key (Expand-Text $Ja) }
        if ($PSBoundParameters.ContainsKey('En')) { Set-Text 'en_US' $key (Expand-Text $En) }
        Save-Langs
    }
    'rename' {
        $key = Get-Key $A; $new = Get-Key $B
        if (-not $keys.Contains($key)) { throw "'$key' がありません" }
        if ($keys.Contains($new)) { throw "'$new' はもうあります" }
        foreach ($f in $langs.Values) { foreach ($e in $f.Entries) { if ($e.Key -ceq $key) { $e.Key = $new } } }
        Save-Langs
    }
    'remove' {
        $key = Get-Key $A
        if (-not $keys.Contains($key)) { throw "'$key' がありません" }
        foreach ($f in $langs.Values) {
            $i = $f.Entries.FindIndex({ param($x) $x.Key -ceq $key })
            if ($i -lt 0) { continue }
            # 消す行に付いていた見出しは次の行へ渡す
            if ($f -eq $src -and $i + 1 -lt $f.Entries.Count) { $f.Entries[$i + 1].Lead.InsertRange(0, $f.Entries[$i].Lead) }
            $f.Entries.RemoveAt($i)
        }
        Save-Langs
    }
    'todo' {
        $code = Get-Code $A
        $out = $B ? $B : "$code.todo.jsonc"
        $have = $langs.Contains($code) ? $langs[$code].ToMap() : @{}
        $enMap = $langs['en_US'].ToMap()
        $file = [TownOfHostL.Modules.LangFile]::new()
        $file.Head.Add('// "" の中に訳を書く。分からない物は空のままでよい。{0} や <color=…> はそのまま残す。')
        foreach ($e in $src.Entries) {
            if (-not $e.Value -or ($have.ContainsKey($e.Key) -and $have[$e.Key].Value)) { continue }
            $english = $enMap.ContainsKey($e.Key) ? $enMap[$e.Key].Value : ''
            $file.Entries.Add([TownOfHostL.Modules.LangFile]::TodoEntry($e.Key, $e.Value, $english))
        }
        [IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($out), $file.Write())
        "$($file.Entries.Count) 個を $out に書きました。埋めたら: ./tools/lang.ps1 merge $code $out"
    }
    'merge' {
        $code = Get-Code $A
        if (-not $langs.Contains($code)) { throw "$code.jsonc がありません。先に ./tools/lang.ps1 new $code" }
        $n = 0
        foreach ($e in (Read-Lang $B).Entries) {
            if (-not $e.Value) { continue }
            if (-not $keys.Contains($e.Key)) { Write-Warning "'$($e.Key)' は知らないキーなので飛ばします"; continue }
            Set-Text $code $e.Key $e.Value
            $n++
        }
        Save-Langs
        "$n 個を取り込みました"
    }
    'new' {
        $code = Get-Code $A
        if ($langs.Contains($code)) { throw "$code.jsonc はもうあります" }
        [IO.File]::WriteAllText((Join-Path $dir "$code.jsonc"), "// Translators:`n{`n}`n")
        "Resources/Lang/$code.jsonc を作りました。訳していない物の一覧: ./tools/lang.ps1 todo $code"
    }
    'format' { Save-Langs }
    'import' {
        # 1 行 = 1 つのキー。区切りは引用符の外の ,
        function Split-Row([string]$line) {
            $v = [Collections.Generic.List[string]]::new(); $start = 0; $q = $false
            for ($i = 0; $i -le $line.Length; $i++) {
                if ($i -lt $line.Length) {
                    if ($line[$i] -eq '"') { $q = -not $q; continue }
                    if ($line[$i] -ne ',' -or $q) { continue }
                }
                $raw = $line.Substring($start, $i - $start)
                if ($raw.Length -ge 2 -and $raw[0] -eq '"' -and $raw[-1] -eq '"') { $raw = $raw.Substring(1, $raw.Length - 2).Replace('""', '"') }
                $v.Add($raw); $start = $i + 1
            }
            , $v
        }
        function Read-Csv([string]$path) {
            $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path)
            $rows = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal); $head = $null
            foreach ($line in [IO.File]::ReadAllLines($path)) {
                if (-not $head) { $head = Split-Row $line; continue }
                if (-not $line -or $line[0] -eq '#') { continue }
                $v = Split-Row $line
                if (-not $v[0] -or $v[0][0] -eq '#') { continue }
                $row = @{}
                for ($i = 1; $i -lt $v.Count -and $i -lt $head.Count; $i++) {
                    $code = [TownOfHostL.Modules.LangFile]::CodeOf([int]$head[$i])
                    if ($code -and $v[$i]) { $row[$code] = Expand-Text $v[$i] }
                }
                $rows[$v[0]] = $row
            }
            $rows
        }
        $rows = Read-Csv $A
        $old = $Base ? (Read-Csv $Base) : $null
        $added = 0; $changed = 0; $kept = 0; $prev = $null
        foreach ($key in $rows.Keys) {
            $row = $rows[$key]
            if (-not $keys.Contains($key)) {
                # 前のバージョンにあったのに今は無いキーは、消した物なので戻さない
                if ($old -and $old.Contains($key)) { continue }
                Add-Key $key '' ($prev -and $keys.Contains($prev) ? $prev : '')
                $added++
            }
            $prev = $key
            foreach ($code in $row.Keys) {
                if (-not $langs.Contains($code)) { Write-Warning "$code.jsonc が無いので $key の訳を飛ばします"; continue }
                $now = $index[$code].ContainsKey($key) ? $index[$code][$key] : $null
                if ($now -and $now.Value -ceq $row[$code]) { continue }
                if ($old -and $old.Contains($key) -and $old[$key][$code] -ceq $row[$code]) { continue }
                # Base があれば「Base のままの訳」は上書きしてよい。それ以外で今の訳があれば -Overwrite の時だけ
                $untouched = $now -and $old -and $old.Contains($key) -and $now.Value -ceq $old[$key][$code]
                if ($now -and $now.Value -and -not $untouched -and -not $Overwrite) { $kept++; Write-Host "そのまま: $code '$key'"; continue }
                Set-Text $code $key $row[$code]
                $changed++
            }
        }
        Save-Langs
        "足したキー $added 個・入れた訳 $changed 個・今の訳を残した物 $kept 個"
    }
}
