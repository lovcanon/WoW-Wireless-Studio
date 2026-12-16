<#
    WoW Wireless Studio - optional shortcuts and startup helper for the portable build.

    This script never copies or uninstalls the application. It only adds or removes
    per-user links to the portable WoWWirelessStudio.exe next to this script.

    Usage:
        powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1
        powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1 -NoGui
        powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1 -Desktop
        powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1 -StartMenu
        powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1 -Startup
        powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1 -Remove
#>
[CmdletBinding(DefaultParameterSetName = 'Gui')]
param(
    [Parameter(ParameterSetName = 'Gui')]
    [switch]$NoGui,
    [Parameter(ParameterSetName = 'Gui')]
    [switch]$Desktop,
    [Parameter(ParameterSetName = 'Gui')]
    [switch]$StartMenu,
    [Parameter(ParameterSetName = 'Gui')]
    [switch]$Startup,
    [Parameter(ParameterSetName = 'Remove')]
    [switch]$Remove
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$AppName       = 'WoW Wireless Studio'
$ExeName       = 'WoWWirelessStudio.exe'
$RunKeyPath    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$RunValueName  = 'WoWWirelessStudio'
$ScriptDir     = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$ScriptDir     = (Resolve-Path -LiteralPath $ScriptDir).Path
$ExePath       = Join-Path $ScriptDir $ExeName
$DesktopLink   = Join-Path ([Environment]::GetFolderPath('Desktop')) "$AppName.lnk"
$StartMenuDir  = [Environment]::GetFolderPath('Programs')
$StartMenuLink = Join-Path $StartMenuDir "$AppName.lnk"

trap {
    $message = $_.Exception.Message
    if ($env:PORTABLE_SHORTCUTS_QUIET -eq '1') {
        [Console]::Error.WriteLine($message)
    } else {
        [System.Windows.Forms.MessageBox]::Show(
            $message,
            $AppName,
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Error) | Out-Null
    }
    exit 1
}

function Assert-PortableExe {
    if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        $message = "Cannot find $ExeName next to this script.`nExtract the whole portable archive and run the script from that folder."
        if ($env:PORTABLE_SHORTCUTS_QUIET -ne '1') {
            [System.Windows.Forms.MessageBox]::Show($message, $AppName) | Out-Null
        } else {
            [Console]::Error.WriteLine($message)
        }
        exit 1
    }
}

function New-AppShortcut([string]$Path, [string]$Arguments = '') {
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($Path)
    $link.TargetPath = $ExePath
    $link.WorkingDirectory = $ScriptDir
    $link.IconLocation = "$ExePath,0"
    $link.Description = if ($Arguments) {
        'Start WoW Wireless Studio minimized in the system tray'
    } else {
        'Control centre for the SteelSeries World of Warcraft Wireless MMO mouse'
    }
    $link.Arguments = $Arguments
    $link.Save()
}

function Remove-AppShortcut([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        Remove-Item -LiteralPath $Path -Force
    }
}

function Set-StartupEntry([bool]$Enabled) {
    if ($Enabled) {
        if (-not (Test-Path -LiteralPath $RunKeyPath)) {
            New-Item -Path $RunKeyPath -Force | Out-Null
        }
        Set-ItemProperty -LiteralPath $RunKeyPath -Name $RunValueName -Value "`"$ExePath`" --minimized" -Type String
    } else {
        $existing = $null
        if (Test-Path -LiteralPath $RunKeyPath) {
            $existing = Get-ItemProperty -LiteralPath $RunKeyPath -Name $RunValueName -ErrorAction SilentlyContinue
        }
        if ($null -ne $existing) {
            Remove-ItemProperty -LiteralPath $RunKeyPath -Name $RunValueName
        }
    }
}

function Show-Result([string]$Message) {
    if ($env:PORTABLE_SHORTCUTS_QUIET -eq '1') {
        Write-Host $Message
    } else {
        [System.Windows.Forms.MessageBox]::Show($Message, $AppName) | Out-Null
    }
}

if ($Remove) {
    Remove-AppShortcut $DesktopLink
    Remove-AppShortcut $StartMenuLink
    Set-StartupEntry $false
    Show-Result "Removed WoW Wireless Studio shortcuts and startup entry.`nThe portable application files were not touched."
    exit 0
}

Assert-PortableExe

if ($PSCmdlet.ParameterSetName -eq 'Gui' -and -not $NoGui -and -not ($Desktop -or $StartMenu -or $Startup)) {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing

    $form = New-Object System.Windows.Forms.Form
    $form.Text = "$AppName - Portable shortcuts"
    $form.StartPosition = 'CenterScreen'
    $form.FormBorderStyle = 'FixedDialog'
    $form.MaximizeBox = $false
    $form.MinimizeBox = $false
    $form.ClientSize = New-Object System.Drawing.Size(450, 265)
    $form.Font = New-Object System.Drawing.Font('Segoe UI', 9.5)

    $intro = New-Object System.Windows.Forms.Label
    $intro.Location = New-Object System.Drawing.Point(20, 16)
    $intro.Size = New-Object System.Drawing.Size(410, 38)
    $intro.Text = 'Optional shortcuts for this portable copy. No files will be copied or installed.'
    $form.Controls.Add($intro)

    $desktopBox = New-Object System.Windows.Forms.CheckBox
    $desktopBox.Text = 'Desktop shortcut'
    $desktopBox.Location = New-Object System.Drawing.Point(24, 64)
    $desktopBox.Size = New-Object System.Drawing.Size(390, 24)
    $desktopBox.Checked = (Test-Path -LiteralPath $DesktopLink) -or $Desktop.IsPresent
    $form.Controls.Add($desktopBox)

    $startMenuBox = New-Object System.Windows.Forms.CheckBox
    $startMenuBox.Text = 'Start Menu shortcut'
    $startMenuBox.Location = New-Object System.Drawing.Point(24, 96)
    $startMenuBox.Size = New-Object System.Drawing.Size(390, 24)
    $startMenuBox.Checked = (Test-Path -LiteralPath $StartMenuLink) -or $StartMenu.IsPresent
    $form.Controls.Add($startMenuBox)

    $startupBox = New-Object System.Windows.Forms.CheckBox
    $startupBox.Text = 'Start with Windows (minimized in the system tray)'
    $startupBox.Location = New-Object System.Drawing.Point(24, 128)
    $startupBox.Size = New-Object System.Drawing.Size(390, 24)
    $startupBox.Checked = ($null -ne (Get-ItemProperty -LiteralPath $RunKeyPath -Name $RunValueName -ErrorAction SilentlyContinue)) -or $Startup.IsPresent
    $form.Controls.Add($startupBox)

    $note = New-Object System.Windows.Forms.Label
    $note.Location = New-Object System.Drawing.Point(24, 160)
    $note.Size = New-Object System.Drawing.Size(402, 36)
    $note.ForeColor = [System.Drawing.Color]::DimGray
    $note.Text = 'Shortcuts point to this folder. Moving the folder later requires updating them.'
    $form.Controls.Add($note)

    $okButton = New-Object System.Windows.Forms.Button
    $okButton.Text = 'Apply'
    $okButton.Location = New-Object System.Drawing.Point(250, 214)
    $okButton.Size = New-Object System.Drawing.Size(82, 30)
    $okButton.DialogResult = [System.Windows.Forms.DialogResult]::OK
    $form.Controls.Add($okButton)

    $cancelButton = New-Object System.Windows.Forms.Button
    $cancelButton.Text = 'Cancel'
    $cancelButton.Location = New-Object System.Drawing.Point(340, 214)
    $cancelButton.Size = New-Object System.Drawing.Size(82, 30)
    $cancelButton.DialogResult = [System.Windows.Forms.DialogResult]::Cancel
    $form.Controls.Add($cancelButton)

    $form.AcceptButton = $okButton
    $form.CancelButton = $cancelButton

    if ($form.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
        exit 0
    }

    $Desktop = [switch]$desktopBox.Checked
    $StartMenu = [switch]$startMenuBox.Checked
    $Startup = [switch]$startupBox.Checked
}

if ($PSCmdlet.ParameterSetName -eq 'Gui') {
    if ($Desktop) {
        New-AppShortcut $DesktopLink
    } else {
        Remove-AppShortcut $DesktopLink
    }

    if ($StartMenu) {
        New-Item -ItemType Directory -Force -Path $StartMenuDir | Out-Null
        New-AppShortcut $StartMenuLink
    } else {
        Remove-AppShortcut $StartMenuLink
    }

    Set-StartupEntry ([bool]$Startup)

    $created = @()
    if ($Desktop) { $created += 'Desktop shortcut' }
    if ($StartMenu) { $created += 'Start Menu shortcut' }
    if ($Startup)  { $created += 'Start with Windows' }
    if ($created.Count -eq 0) {
        $summary = 'All optional shortcuts and startup were cleared.'
    } else {
        $summary = 'Applied: ' + ($created -join ', ') + '.'
    }
    Show-Result "$summary`n`nProgram location: $ScriptDir"
}
