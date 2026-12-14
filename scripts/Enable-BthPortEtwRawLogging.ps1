#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param()

$registryPath = 'HKLM:\SYSTEM\CurrentControlSet\Services\BthPort\Parameters'

Write-Warning 'This enables raw Bluetooth driver ETW payload logging. Captured Bluetooth data may contain device/protocol information.'
Write-Warning 'The application does not change these settings automatically. Review your organization security policy before proceeding.'

if (-not $PSCmdlet.ShouldProcess($registryPath, 'Enable BthPort raw ETW payload logging')) {
    return
}

New-Item -Path $registryPath -Force | Out-Null
New-ItemProperty -Path $registryPath -Name 'EtwLogSensitiveData' -PropertyType DWord -Value 1 -Force | Out-Null
New-ItemProperty -Path $registryPath -Name 'MaxEtwBytes' -PropertyType DWord -Value 1024 -Force | Out-Null
New-ItemProperty -Path $registryPath -Name 'EtwDropLargeEvents' -PropertyType DWord -Value 0 -Force | Out-Null

Write-Host 'BthPort ETW raw logging settings have been written.'
Write-Warning 'BthPort.sys may only apply the new settings after cycling the Bluetooth adapter or rebooting Windows.'
Write-Warning 'To revert, remove these three values from the Parameters key or restore their previous values.'
