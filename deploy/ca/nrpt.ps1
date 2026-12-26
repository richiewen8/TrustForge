$ErrorActionPreference = 'Stop'
$zone = '.' + $env:TF_ZONE
$tag = 'TrustForge endpoint v1 ' + $zone
$owned = @(Get-DnsClientNrptRule | Where-Object { $_.Comment -eq $tag })
if (!$env:TF_DNS) {
    foreach ($rule in $owned) { Remove-DnsClientNrptRule -Name $rule.Name -Force }
    if ($owned.Count) { Clear-DnsClientCache }
    exit 0
}
if ($owned.Count -gt 1) { throw 'Duplicate TrustForge rules' }
if (!$owned.Count) {
    if (Get-DnsClientNrptPolicy -Effective | Where-Object { $_.Namespace -contains $zone }) {
        throw 'Existing DNS policy for this namespace'
    }
    Add-DnsClientNrptRule -Namespace $zone -NameServers $env:TF_DNS -Comment $tag
    Clear-DnsClientCache
} elseif (($owned[0].NameServers -join ',') -ne $env:TF_DNS) {
    Set-DnsClientNrptRule -Name $owned[0].Name -NameServers $env:TF_DNS
    Clear-DnsClientCache
}
if (!(Get-DnsClientNrptPolicy -Effective | Where-Object { $_.Namespace -contains $zone -and $_.NameServers -contains $env:TF_DNS })) {
    throw 'NRPT not effective. Check Group Policy.'
}
