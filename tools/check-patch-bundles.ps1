# ビルドした TownOfHost_L.dll を読み、Harmony のパッチのクラスがどれも [PatchBundle] で束を名乗っているかを確かめる。
# 束を名乗っていないパッチは、モードの切り替え (本編のかくれんぼ・客の間) でどう扱われるかが決まらないので止める。
# -List を付けると、束ごとのクラスの一覧を出す。
param(
    [string]$Dll = (Join-Path $PSScriptRoot '../build/TownOfHost_L.dll'),
    [switch]$List
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Dll)) { Write-Error "DLL がありません: $Dll (先にビルドする)"; exit 2 }

Add-Type -AssemblyName System.Reflection.Metadata
$fs = [IO.File]::OpenRead((Resolve-Path $Dll))
try {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($fs)
    $md = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $K = [System.Reflection.Metadata.HandleKind]

    function Get-AttrTypeName($h) {
        $ctor = $md.GetCustomAttribute($h).Constructor
        if ($ctor.Kind -eq $K::MemberReference) {
            $p = $md.GetMemberReference([System.Reflection.Metadata.MemberReferenceHandle]$ctor).Parent
            if ($p.Kind -eq $K::TypeReference) { return $md.GetString($md.GetTypeReference([System.Reflection.Metadata.TypeReferenceHandle]$p).Name) }
            if ($p.Kind -eq $K::TypeDefinition) { return $md.GetString($md.GetTypeDefinition([System.Reflection.Metadata.TypeDefinitionHandle]$p).Name) }
        }
        elseif ($ctor.Kind -eq $K::MethodDefinition) {
            $m = $md.GetMethodDefinition([System.Reflection.Metadata.MethodDefinitionHandle]$ctor)
            return $md.GetString($md.GetTypeDefinition($m.GetDeclaringType()).Name)
        }
        return ''
    }
    function Get-Bundle($td) {
        foreach ($h in $td.GetCustomAttributes()) {
            if ((Get-AttrTypeName $h) -eq 'PatchBundleAttribute') {
                $blob = $md.GetBlobReader($md.GetCustomAttribute($h).Value)
                $null = $blob.ReadUInt16()
                return $blob.ReadInt32()
            }
        }
        return $null
    }
    function Get-FullName($td) {
        $d = $td.GetDeclaringType()
        $n = $md.GetString($td.Name)
        if (-not $d.IsNil) { return (Get-FullName ($md.GetTypeDefinition($d))) + '+' + $n }
        return $md.GetString($td.Namespace) + '.' + $n
    }
    function Test-Patch($td) {
        foreach ($h in $td.GetCustomAttributes()) { if ((Get-AttrTypeName $h) -like 'Harmony*') { return $true } }
        foreach ($mh in $td.GetMethods()) {
            foreach ($h in $md.GetMethodDefinition($mh).GetCustomAttributes()) { if ((Get-AttrTypeName $h) -like 'Harmony*') { return $true } }
        }
        return $false
    }

    # PatchBundles の値と名前 (Core/Modes/PatchBundles.cs と揃える)
    $names = @{ 1 = 'Standard'; 2 = 'Core'; 4 = 'VanillaHideAndSeek'; 8 = 'Settings'; 16 = 'Host'; 5 = 'EveryMode' }
    $rows = foreach ($th in $md.TypeDefinitions) {
        $td = $md.GetTypeDefinition($th)
        if (-not (Test-Patch $td)) { continue }
        $b = $null; $t = $td
        while ($true) {
            $b = Get-Bundle $t
            if ($null -ne $b) { break }
            $d = $t.GetDeclaringType()
            if ($d.IsNil) { break }
            $t = $md.GetTypeDefinition($d)
        }
        $name = if ($null -eq $b) { '(なし)' } elseif ($names.ContainsKey([int]$b)) { $names[[int]$b] } else { "($b)" }
        [pscustomobject]@{ Bundle = $name; Type = (Get-FullName $td) }
    }
}
finally { $fs.Dispose() }

if ($List) { $rows | Sort-Object Bundle, Type | ForEach-Object { "{0}`t{1}" -f $_.Bundle, $_.Type } }
$rows | Group-Object Bundle | Sort-Object Name | ForEach-Object { Write-Host ("{0,-20} {1}" -f $_.Name, $_.Count) }

$bad = @($rows | Where-Object { $_.Bundle.StartsWith('(') })
if ($bad.Count -gt 0) {
    Write-Host ''
    Write-Host "束を名乗っていない・1 つの束でないパッチが $($bad.Count) 個あります。クラスに [PatchBundle(PatchBundles.…)] を付けてください:" -ForegroundColor Red
    $bad | ForEach-Object { Write-Host "  $($_.Bundle) $($_.Type)" }
    exit 1
}
Write-Host 'パッチの束の宣言: OK'
