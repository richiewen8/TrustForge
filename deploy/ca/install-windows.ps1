#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$pin = Read-Host 'Offline signing PEM SHA256'
if ((Get-FileHash .\signing.pem -Algorithm SHA256).Hash -ne $pin) { throw 'Signing key mismatch' }
$config = Get-Content .\config.json -Raw -Encoding UTF8 | ConvertFrom-Json
if ($config.pin -ne $pin -or $config.token -notmatch '^[a-f0-9]{64}$') { throw 'Invalid device configuration' }
$dir = Join-Path $env:ProgramData TrustForgeAgent
if (Test-Path -LiteralPath $dir) {
    if ((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link' }
    if ((Get-Acl -LiteralPath $dir).GetOwner([Security.Principal.SecurityIdentifier]).Value -notin 'S-1-5-18','S-1-5-32-544') { throw 'Unexpected owner' }
    if ((Get-FileHash "$dir\signing.pem" -Algorithm SHA256).Hash -ne $pin) { throw 'Existing key mismatch' }
} else {
    New-Item -ItemType Directory -Path $dir | Out-Null
}
& icacls.exe $dir /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE) { throw 'ACL setup failed' }
& icacls.exe $dir /setowner '*S-1-5-32-544' | Out-Null
if ($LASTEXITCODE) { throw 'Owner setup failed' }
Copy-Item -LiteralPath '.\trustforge-agent.exe','.\config.json','.\signing.pem' -Destination $dir -Force
$action = New-ScheduledTaskAction -Execute "$dir\trustforge-agent.exe"
$boot = New-ScheduledTaskTrigger -AtStartup
$timer = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Hours 6)
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -RestartCount 24 -RestartInterval (New-TimeSpan -Minutes 15) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName TrustForgeAgent -Action $action -Trigger $boot,$timer -Settings $settings -User SYSTEM -RunLevel Highest -Force | Out-Null
Start-ScheduledTask -TaskName TrustForgeAgent
