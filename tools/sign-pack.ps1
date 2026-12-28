# 役職パックに管理者の署名を付ける。秘密鍵はパスワード付きのファイルで管理者の PC にだけ置き、サーバー・リポジトリ・チャットには置かない。
#
#   鍵を作る (最初の 1 回):
#     pwsh -File tools/sign-pack.ps1 newkey -Key <秘密鍵の保存先>
#     表示された公開鍵を Modules/RolePacks/PackSign.cs の Keys に入れる
#   署名する (パックを公開・更新するたび):
#     pwsh -File tools/sign-pack.ps1 sign -Key <秘密鍵> -Dll <中身を確かめた DLL> [-Id <パックの ID>]
#     サーバーの一覧の行と DLL が同じ中身かを照らしてから署名する。表示された sig を、一覧のその行の "sig" に入れる
#
# 署名する文 (Modules/RolePacks/PackSign.cs と同じ形):
#   TOHL-PACK-1 / ID / 対応バージョン / DLL の sha256 / 役職の番号 (名前順に「名前=番号」を , でつなぐ) を改行でつないだ物
param(
    [Parameter(Mandatory, Position = 0)] [ValidateSet('newkey', 'sign')] [string] $Verb,
    [Parameter(Mandatory)] [string] $Key,
    [string] $Dll = '',
    [string] $Id = '',
    [string] $List = 'https://srv.nkzk.win/packs',
    [securestring] $Password
)
$ErrorActionPreference = 'Stop'
if (-not $Password) { $Password = Read-Host '秘密鍵のパスワード' -AsSecureString }
$pass = [Net.NetworkCredential]::new('', $Password).Password
$ec = [Security.Cryptography.ECDsa]::Create()
try {
    if ($Verb -eq 'newkey') {
        if (Test-Path -LiteralPath $Key) { throw "もうあります: $Key" }
        if ($pass.Length -lt 12) { throw 'パスワードは 12 文字以上にしてください' }
        $ec.GenerateKey([Security.Cryptography.ECCurve]::CreateFromFriendlyName('nistP256'))
        $pbe = [Security.Cryptography.PbeParameters]::new('Aes256Cbc', 'SHA256', 600000)
        Set-Content -LiteralPath $Key -Value $ec.ExportEncryptedPkcs8PrivateKeyPem($pass, $pbe) -NoNewline
        "公開鍵: $([Convert]::ToBase64String($ec.ExportSubjectPublicKeyInfo()))"
        return
    }
    $ec.ImportFromEncryptedPem((Get-Content -LiteralPath $Key -Raw), $pass)
    if (-not $Id) { $Id = [IO.Path]::GetFileNameWithoutExtension($Dll) }
    $json = if ($List -match '^https://') { (Invoke-WebRequest -Uri $List).Content } else { Get-Content -LiteralPath $List -Raw }
    $item = @(($json | ConvertFrom-Json).packs | Where-Object { $_.id -ceq $Id })
    if ($item.Count -ne 1) { throw "一覧に $Id がありません" }
    $item = $item[0]
    $sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $Dll).Hash.ToLowerInvariant()
    if ($sha -cne $item.sha) { throw "一覧の中身と手元の DLL が違います (一覧 $($item.sha) / 手元 $sha)" }
    $names = [string[]]@($item.slots.PSObject.Properties | ForEach-Object Name)
    [Array]::Sort($names, [StringComparer]::Ordinal)
    $slots = ($names | ForEach-Object { "$_=$($item.slots.$_)" }) -join ','
    $message = "TOHL-PACK-1`n$Id`n$($item.v)`n$sha`n$slots"
    Write-Host "署名する内容:`n$message"
    $sig = $ec.SignData([Text.Encoding]::UTF8.GetBytes($message), [Security.Cryptography.HashAlgorithmName]::SHA256)
    "sig: $([Convert]::ToBase64String($sig))"
}
finally { $ec.Dispose() }
