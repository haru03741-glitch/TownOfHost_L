<#
.SYNOPSIS
    ビルドした DLL を読み、役職 (CustomRoles) の値に頼っている所を探す。

.DESCRIPTION
    役職の身元は名前 (Roles/Core/RoleIds.cs の Key)。CustomRoles の値は起動している間だけの札で、
    外から足した役職では起動のたびに変わり、Enum の一覧にも名前にも出てこない。
    次の書き方は、外から足した役職で名前が数字になったり、一覧から抜けたりするので止める。
      role.ToString() / $"{role}" / "" + role      → role.Key()
      Enum.GetValues / GetAllValues<CustomRoles>   → RoleIds.All
      Enum.TryParse / Parse / IsDefined / GetName  → RoleIds.TryParse / Parse / Exists / Key
      role < CustomRoles.StartAddon など           → role.IsAttribute() / role.IsStandardMain()
#>
param([string]$Dll = (Join-Path $PSScriptRoot '../build/TownOfHost_L.dll'), [string]$Cecil)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Dll)) { Write-Error "DLL がありません: $Dll (先にビルドする)"; exit 2 }
if (-not $Cecil) {
    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
    $Cecil = Get-ChildItem (Join-Path $packages 'mono.cecil') -Recurse -Filter Mono.Cecil.dll -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '[\\/]netstandard2\.0[\\/]' } | Sort-Object FullName | Select-Object -Last 1 -ExpandProperty FullName
}
if (-not $Cecil) { Write-Error 'Mono.Cecil.dll が見つかりません (先に dotnet build で NuGet を取るか、-Cecil で渡す)'; exit 2 }
Add-Type -Path $Cecil

$found = 0
$module = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path $Dll).Path)
function Get-Types($types) { foreach ($t in $types) { $t; if ($t.HasNestedTypes) { Get-Types $t.NestedTypes } } }
foreach ($type in (Get-Types $module.Types)) {
    if ($type.Name -eq 'RoleIds' -or $type.DeclaringType.Name -eq 'RoleIds') { continue }
    foreach ($method in $type.Methods) {
        if (-not $method.HasBody) { continue }
        foreach ($ins in $method.Body.Instructions) {
            $op = $ins.Operand
            if ($null -eq $op) { continue }
            $why = $null
            if ($op -is [Mono.Cecil.TypeReference] -and $op.Name -eq 'CustomRoles') {
                if ($ins.OpCode.Name -eq 'constrained.' -and $ins.Next.Operand.Name -eq 'ToString') { $why = 'ToString() → Key()' }
                elseif ($ins.OpCode.Name -eq 'ldtoken') { $why = 'typeof(CustomRoles) → RoleIds' }
            }
            elseif ($op -is [Mono.Cecil.GenericInstanceMethod] -and @($op.GenericArguments | Where-Object Name -EQ 'CustomRoles').Count -gt 0) {
                if ($op.DeclaringType.Name -in 'Enum', 'EnumHelper') { $why = "$($op.DeclaringType.Name).$($op.Name) → RoleIds" }
                elseif ($op.Name -eq 'AppendFormatted') { $why = '文字列の中の {role} → {role.Key()}' }
            }
            if ($why) { Write-Host "$($type.FullName).$($method.Name): $why" -ForegroundColor Red; $found++ }
        }
    }
}
$module.Dispose()

# 値の大小で分けている所 (ソースがある時だけ)。コンパイルした後は型が消えるので、書いた物で見る
$root = Split-Path -Parent $PSScriptRoot
$allowed = 'Roles/Core/RoleIds.cs', 'Roles/Core/PortedHelpers.cs'
foreach ($file in Get-ChildItem $root -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '[\\/](build|build-android|bin|obj|tools|\.[^\\/]+)[\\/]' }) {
    $rel = [IO.Path]::GetRelativePath($root, $file.FullName).Replace('\', '/')
    if ($rel -in $allowed) { continue }
    $n = 0
    foreach ($line in [IO.File]::ReadLines($file.FullName)) {
        $n++
        if ($line -match '(?<![=])[<>]=?\s*CustomRoles\.(StartAddon|NotAssigned|MaxMain|MaxAddon)\b' -and $line -notmatch 'IsAdded\(\)|<= CustomRoles\.NotAssigned|> CustomRoles\.NotAssigned') {
            Write-Host "$rel 行 ${n}: 役職の値の大小で分けている → IsAttribute() / IsStandardMain()" -ForegroundColor Red
            $found++
        }
    }
}
if ($found -gt 0) { Write-Host "役職の値に頼っている所が $found 個あります。" -ForegroundColor Red; exit 1 }
Write-Host '役職の値に頼っている所はありません。'
