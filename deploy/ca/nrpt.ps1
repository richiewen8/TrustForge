$ErrorActionPreference = 'Stop'
$zone = '.' + $env:TF_ZONE
$tag = 'TrustForge endpoint v1 ' + $zone
$rules = @(Get-DnsClientNrptRule)
$owned = @($rules | Where-Object { $_.Comment -eq $tag -and @($_.Namespace).Count -eq 1 -and $_.Namespace -contains $zone })
if (!$env:TF_DNS) {
    foreach ($rule in $owned) { Remove-DnsClientNrptRule -Name $rule.Name -Force }
    if ($owned.Count) { Clear-DnsClientCache }
    exit 0
}
if ($owned.Count -gt 1) { throw 'Duplicate TrustForge rules' }
# Respect external rules, including parent suffixes and catch-all policies.
function Test-TrustForgeOverlap($namespaces) {
    foreach ($entry in $namespaces) {
        $other = '.' + $entry.Trim('.').ToLowerInvariant()
        if ($other -eq '.' -or $zone.EndsWith($other) -or $other.EndsWith($zone)) { return $true }
    }
    return $false
}
foreach ($rule in $rules) {
    if ($rule.Comment -ne $tag -and (Test-TrustForgeOverlap $rule.Namespace)) {
        throw 'Existing local DNS policy overlaps this namespace'
    }
}
foreach ($rule in Get-DnsClientNrptPolicy -Effective) {
    if ($owned.Count -and $rule.Namespace -contains $zone -and $rule.NameServers -contains @($owned[0].NameServers)[0]) { continue }
    if (Test-TrustForgeOverlap $rule.Namespace) { throw 'Existing effective DNS policy overlaps this namespace' }
}
if (!$owned.Count) {
    Add-DnsClientNrptRule -Namespace $zone -NameServers $env:TF_DNS -Comment $tag
    Clear-DnsClientCache
} elseif (($owned[0].NameServers -join ',') -ne $env:TF_DNS) {
    Set-DnsClientNrptRule -Name $owned[0].Name -NameServers $env:TF_DNS
    Clear-DnsClientCache
}
if (!(Get-DnsClientNrptPolicy -Effective | Where-Object { $_.Namespace -contains $zone -and $_.NameServers -contains $env:TF_DNS })) {
    throw 'NRPT not effective. Check Group Policy.'
}
