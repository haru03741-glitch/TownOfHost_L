<#
.SYNOPSIS
    設定 (OptionItem) の保存のキーが重なりそうな所を、ビルド前に静的に探す。

.DESCRIPTION
    設定は保存のキー (親をたどった名前の道筋。Modules/OptionItem/OptionItem.cs の Key) で引く。
    同じ親の下に同じ名前の設定が 2 つあると、起動時に 2 つ目以降へ #2・#3… が付く。
    番号は作る順で決まるので、間に設定を足すと番号がずれて、保存した値が別の設定へ移る。
    重なる設定には SetKeyName で別の名前を付ける。

    ここで探すのは、同じ関数の中で、同じ名前の式と同じ親で作っている Create の組。
    役職のタスクの設定 (OverrideTasksData.Create) も、同じ関数の中に 2 つ以上あれば同じ決まりで探す
    (1 つだけなら SetKeyName は要らない)。メニューに出す役職の並び順の番号 (offsetId) の重なりも見る。
      XxxOptionItem.Create(RoleInfo, <名前>, ...)  親は役職の出現率 (または .SetParent / 最後の引数)
      XxxOptionItem.Create(<名前>, ...)            親は .SetParent の引数 (無ければ無し)
    同じ文か、作った変数への次の文で SetKeyName を呼んでいれば数えない。

    ループの中で 1 回だけ書いた Create (役職ごとに作る設定など) や、別の関数で作って同じ親へ付ける物は
    ここでは見つからない。起動時の OptionItem.FinalizeKeys が重なりをエラーで出す (DEBUG ビルドでは画面にも出す)。
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$optTypes = 'BooleanOptionItem|IntegerOptionItem|FloatOptionItem|StringOptionItem|TextOptionItem|ObjectOptionitem|FilterOptionItem'
$createRx = [regex]"\b(?:$optTypes)\s*\.\s*Create\s*\("
$roleInfoRx = [regex]'^(?:\w+\.)*(?:RoleInfo|roleInfo|info|Info)$'
$methodRx = [regex]'(?m)^[ \t]*(?:(?:public|private|internal|protected|static|override|virtual|sealed|async)\s+)+[\w<>\[\],.? ]+\s+\w+\s*\([^;{]*\)\s*(?:=>|\{|$)'

# コメントを空白に置き換える。文字列の中の // は残し、行番号がずれないよう改行は保つ。
function Remove-Comments([string]$src) {
    $sb = [System.Text.StringBuilder]::new($src.Length)
    $i = 0; $n = $src.Length
    while ($i -lt $n) {
        $c = $src[$i]
        if ($c -eq '"' -or $c -eq "'") {
            $q = $c; [void]$sb.Append($c); $i++
            while ($i -lt $n -and $src[$i] -ne $q) {
                if ($src[$i] -eq '\') { [void]$sb.Append($src[$i]); $i++ }
                if ($i -lt $n) { [void]$sb.Append($src[$i]); $i++ }
            }
            if ($i -lt $n) { [void]$sb.Append($src[$i]); $i++ }
            continue
        }
        if ($c -eq '/' -and $i + 1 -lt $n -and $src[$i + 1] -eq '/') {
            while ($i -lt $n -and $src[$i] -ne "`n") { [void]$sb.Append(' '); $i++ }
            continue
        }
        if ($c -eq '/' -and $i + 1 -lt $n -and $src[$i + 1] -eq '*') {
            while ($i -lt $n -and -not ($src[$i] -eq '*' -and $i + 1 -lt $n -and $src[$i + 1] -eq '/')) {
                [void]$sb.Append($(if ($src[$i] -eq "`n") { "`n" } else { ' ' })); $i++
            }
            [void]$sb.Append('  '); $i += 2
            continue
        }
        [void]$sb.Append($c); $i++
    }
    $sb.ToString()
}

# s[start] は '(' の次。引数の文字列の並びと、閉じ括弧の位置を返す
function Split-Args([string]$s, [int]$start) {
    $depth = 0; $a = $start; $args_ = [System.Collections.Generic.List[string]]::new(); $i = $start
    while ($i -lt $s.Length) {
        $c = $s[$i]
        if ($c -eq '"' -or $c -eq "'") {
            $q = $c; $i++
            while ($i -lt $s.Length -and $s[$i] -ne $q) { if ($s[$i] -eq '\') { $i++ }; $i++ }
        }
        elseif ('([{'.Contains($c)) { $depth++ }
        elseif (')]}'.Contains($c)) {
            if ($depth -eq 0) { $args_.Add($s.Substring($a, $i - $a).Trim()); return , @($args_, $i) }
            $depth--
        }
        elseif ($c -eq ',' -and $depth -eq 0) { $args_.Add($s.Substring($a, $i - $a).Trim()); $a = $i + 1 }
        $i++
    }
    return , @($args_, $i)
}

$found = 0; $calls = 0
$files = Get-ChildItem -Path $root -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\(build|bin|obj|\.git|\.vs)\\' }
$sources = @{}
foreach ($file in $files) {
    $src = Remove-Comments ([System.IO.File]::ReadAllText($file.FullName))
    $sources[$file.FullName] = $src
    $methodStarts = @($methodRx.Matches($src) | ForEach-Object { $_.Index })
    $groups = @{}
    foreach ($m in $createRx.Matches($src)) {
        $calls++
        $r = Split-Args $src ($m.Index + $m.Length)
        $a = $r[0]; $end = $r[1]
        if ($a.Count -eq 0) { continue }
        $isRole = $roleInfoRx.IsMatch($a[0])
        $name = if ($isRole -and $a.Count -gt 1) { $a[1] } else { $a[0] }
        $semi = $src.IndexOf(';', $end); if ($semi -lt 0) { $semi = $src.Length - 1 }
        $stmt = $src.Substring($end, $semi - $end)
        if ($stmt.Contains('SetKeyName')) { continue }
        # 作った変数への次の文の SetKeyName (型を保つため分けて書いた物)
        $lineStart = $src.LastIndexOf("`n", $m.Index) + 1
        $lhs = [regex]::Match($src.Substring($lineStart, $m.Index - $lineStart), '(\w+)\s*=\s*$')
        if ($lhs.Success) {
            $next = $src.Substring($semi + 1, [Math]::Min(200, $src.Length - $semi - 1))
            if ($next -match "^\s*$([regex]::Escape($lhs.Groups[1].Value))\s*\.\s*SetKeyName\s*\(") { continue }
        }
        $pm = [regex]::Match($stmt, '\.SetParent\(([^;]*?)\)\s*(?:\.|$)')
        $parent = if ($pm.Success) { $pm.Groups[1].Value.Trim() } elseif ($isRole) { 'role' } else { 'none' }
        if ($isRole -and -not $pm.Success -and $a.Count -ge 6 -and $a[$a.Count - 1] -match '^(Option\w*|\w*Opt\w*|parent)$') { $parent = $a[$a.Count - 1] }
        $method = ($methodStarts | Where-Object { $_ -lt $m.Index } | Select-Object -Last 1)
        $line = ([regex]::Matches($src.Substring(0, $m.Index), "`n")).Count + 1
        $key = "$method|$name|$parent"
        if (-not $groups.ContainsKey($key)) { $groups[$key] = [System.Collections.Generic.List[int]]::new() }
        $groups[$key].Add($line)
    }
    # 役職名つきのタスクの設定は、どの役職の分も同じ名前 doOverride%role% になる
    foreach ($m in [regex]::Matches($src, '\bOverrideTasksData\s*\.\s*Create\s*\(')) {
        $before = $src.Substring([Math]::Max(0, $m.Index - 80), [Math]::Min(80, $m.Index))
        if ($before -match 'static\s+$') { continue }
        $r = Split-Args $src ($m.Index + $m.Length)
        $a = $r[0]; $end = $r[1]
        $semi = $src.IndexOf(';', $end); if ($semi -lt 0) { $semi = $src.Length - 1 }
        if ($src.Substring($end, $semi - $end).Contains('SetKeyName')) { continue }
        $named = if (@($a | Where-Object { $_ -match 'CustomRoles\.' -and $_ -notmatch '\[' }).Count -gt 0) { 'doOverride%role%' } else { 'doOverride' }
        $opts = @($a | Select-Object -Skip 1 | Where-Object { $_ -notmatch 'CustomRoles\.|^tasks\s*:|^\(' -or $_ -match '\[' })
        $parent = if ($opts.Count -gt 0) { $opts[0] } else { 'role' }
        $method = ($methodStarts | Where-Object { $_ -lt $m.Index } | Select-Object -Last 1)
        $line = ([regex]::Matches($src.Substring(0, $m.Index), "`n")).Count + 1
        $key = "$method|$named|$parent"
        if (-not $groups.ContainsKey($key)) { $groups[$key] = [System.Collections.Generic.List[int]]::new() }
        $groups[$key].Add($line)
    }
    foreach ($k in $groups.Keys) {
        if ($groups[$k].Count -lt 2) { continue }
        $parts = $k.Split('|')
        $rel = [System.IO.Path]::GetRelativePath($root, $file.FullName)
        Write-Host "$rel 行 $($groups[$k] -join ', '): 名前 $($parts[1]) / 親 $($parts[2]) の設定が重なる。SetKeyName で別の名前を付ける" -ForegroundColor Red
        $found++
    }
}

Write-Host "設定の Create: $calls 件"

# 役職の並び順の番号 (SimpleRoleInfo の configId)。重なると、設定画面の並びが役職の登録された順まかせになる
$bands = @{}
foreach ($src in $sources.get_Values()) {
    $e = [regex]::Match($src, 'enum\s+offsetId\s*\{([^}]*)\}')
    if ($e.Success) { foreach ($v in [regex]::Matches($e.Groups[1].Value, '(\w+)\s*=\s*(\d+)')) { $bands[$v.Groups[1].Value] = [int]$v.Groups[2].Value } }
}
$roleIds = @{}; $roleCount = 0; $sameId = 0
foreach ($path in $sources.get_Keys()) {
    $src = $sources[$path]
    foreach ($m in [regex]::Matches($src, '\bSimpleRoleInfo\s*\.\s*Create\s*\(')) {
        $r = Split-Args $src ($m.Index + $m.Length)
        $text = $r[0] -join ','
        if ($text.Contains('DontShowOption')) { continue }
        $o = [regex]::Match($text, 'offsetId\s*\.\s*(\w+)\s*(?:\+\s*(\d+))?')
        if (-not $o.Success -or -not $bands.ContainsKey($o.Groups[1].Value)) { continue }
        $roleCount++
        $id = $bands[$o.Groups[1].Value] + $(if ($o.Groups[2].Success) { [int]$o.Groups[2].Value } else { 0 })
        $rel = [System.IO.Path]::GetRelativePath($root, $path)
        if ($roleIds.ContainsKey($id)) {
            Write-Host "$rel と $($roleIds[$id]): 役職の並び順の番号 $id が重なる。offsetId の帯か、足す数を変える" -ForegroundColor Red
            $sameId++
        }
        else { $roleIds[$id] = $rel }
    }
}
Write-Host "並び順の番号を見た役職: $roleCount 件"

# 作ったのにどこからも読まない設定 (メニューには出るが、変えても何も変わらない)。
# OptionItem の変数で、宣言と代入 (`X = ...`) のほかに名前が 1 度も出てこない物を探す。
# 子の設定の SetParent に渡すだけの見出しも「読む」に数える。private の変数は同じファイルの中だけで数える。
$declRx = [regex]'(?m)^[ \t]*((?:(?:public|private|internal|protected|static|readonly)\s+)*)\w*OptionItem\s+(\w+)\s*(?:;|=(?!=))'
$unread = 0
# 宣言された名前だけを数える (全部の識別子を数えると遅い)
$declNames = [System.Collections.Generic.HashSet[string]]::new()
foreach ($src in $sources.get_Values()) { foreach ($d in $declRx.Matches($src)) { [void]$declNames.Add($d.Groups[2].Value) } }
$alternation = ($declNames | ForEach-Object { [regex]::Escape($_) }) -join '|'
$identRx = [regex]('(?<!\w)(' + $alternation + ')\b(\s*=(?!=|>))?')
# 名前ごとの「読み」の数 (代入の左辺を除く)。Dictionary は返す時に展開されないよう , を付ける
function Get-Reads([string]$src) {
    $reads = [System.Collections.Generic.Dictionary[string, int]]::new()
    foreach ($m in $identRx.Matches($src)) {
        if ($m.Groups[2].Success) { continue }
        $id = $m.Groups[1].Value
        $c = 0; [void]$reads.TryGetValue($id, [ref]$c); $reads[$id] = $c + 1
    }
    , $reads
}
$fileReads = @{}
$globalReads = [System.Collections.Generic.Dictionary[string, int]]::new()
foreach ($path in $sources.get_Keys()) {
    $r = Get-Reads $sources[$path]
    $fileReads[$path] = $r
    foreach ($kv in $r.GetEnumerator()) {
        $c = 0; [void]$globalReads.TryGetValue($kv.Key, [ref]$c); $globalReads[$kv.Key] = $c + $kv.Value
    }
}
foreach ($path in $sources.get_Keys()) {
    $src = $sources[$path]
    foreach ($d in $declRx.Matches($src)) {
        $name = $d.Groups[2].Value
        $isPrivate = -not ($d.Groups[1].Value -match '\b(public|internal|protected)\b')
        # if の結果を代入すると Dictionary が展開されるので、枝の中で代入する
        if ($isPrivate) { $table = $fileReads[$path] } else { $table = $globalReads }
        $reads = 0
        [void]$table.TryGetValue($name, [ref]$reads)
        # `OptionItem X;` の宣言そのものは「;」が続くので読みに数えられている
        if ($d.Value.TrimEnd().EndsWith(';')) { $reads-- }
        if ($reads -gt 0) { continue }
        $line = ([regex]::Matches($src.Substring(0, $d.Index), "`n")).Count + 1
        $rel = [System.IO.Path]::GetRelativePath($root, $path)
        Write-Host "$rel 行 ${line}: 設定 $name を作っているが、どこからも読んでいない" -ForegroundColor Red
        $unread++
    }
}

if ($found -gt 0 -or $unread -gt 0 -or $sameId -gt 0) {
    if ($found -gt 0) { Write-Host "保存のキーが重なりそうな組が $found 個あります。" -ForegroundColor Red }
    if ($unread -gt 0) { Write-Host "読まれない設定が $unread 個あります。使うか、消してください。" -ForegroundColor Red }
    if ($sameId -gt 0) { Write-Host "役職の並び順の番号の重なりが $sameId 個あります。" -ForegroundColor Red }
    exit 1
}
Write-Host "保存のキーが重なりそうな組と、並び順の番号の重なりと、読まれない設定はありません。"
