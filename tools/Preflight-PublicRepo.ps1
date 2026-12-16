<#
.SYNOPSIS
    Checks that private vendor materials, obvious secrets, and unfinished
    licensing placeholders are kept out of the public repository tree.

.DESCRIPTION
    Run from the repository root before the first public push and before every
    release. This is an engineering hygiene check, not a legal opinion and not
    a substitute for a full secret/history audit.
#>
[CmdletBinding(DefaultParameterSetName = 'Default')]
param(
    [Parameter(ParameterSetName = 'Explicit')]
    [string]$RepoRoot,

    [Parameter(ParameterSetName = 'Explicit')]
    [string]$Path,

    [Parameter()]
    [switch]$ListOnly
)

$ErrorActionPreference = 'Stop'
$errors = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]

function Add-Error([string]$Message) {
    $errors.Add($Message) | Out-Null
}

function Add-Warning([string]$Message) {
    $warnings.Add($Message) | Out-Null
}

function Normalize-RelativePath([string]$Value) {
    $result = $Value -replace '\\', '/'
    if ($result.StartsWith('./')) {
        $result = $result.Substring(2)
    }
    return $result.TrimStart('/')
}

function Get-ForbiddenPathReason([string]$RelativePath) {
    $path = Normalize-RelativePath $RelativePath

    if ($path -match '^(\.git/|_private/|bin/|obj/|publish/|NuGet/|\.dotnet-home/)' -or
        $path -match '/(_private|bin|obj|publish|NuGet|\.dotnet-home)/') {
        return "build/private directory: $path"
    }

    if ($path -match '^assets/' -and $path -ne 'assets/README.md') {
        return "local-only vendor/artwork asset: $path"
    }

    if ($path -match '(^|/)PROJECT_PLAN\.md$' -or $path -match '(^|/)ui-[^/]+\.(png|jpe?g|webp|bmp|gif)$') {
        return "private working material: $path"
    }

    $forbiddenExtensions = @(
        '.dll', '.exe', '.lib', '.pdb', '.msi', '.obj', '.o', '.a', '.so',
        '.dylib', '.dmg', '.class', '.jar', '.ico', '.png', '.jpg', '.jpeg',
        '.webp', '.bmp', '.gif', '.pdf', '.svg', '.zip', '.7z', '.rar',
        '.nupkg', '.snupkg', '.pfx', '.p12', '.snk', '.key', '.pem', '.cer',
        '.crt', '.jks', '.keystore'
    )
    $extension = [System.IO.Path]::GetExtension($path).ToLowerInvariant()
    if ($forbiddenExtensions -contains $extension) {
        return "binary/archive/image extension '$extension': $path"
    }

    return $null
}

function Get-CandidateFiles([string]$Root) {
    $result = New-Object System.Collections.Generic.List[string]
    $gitDirectory = Join-Path $Root '.git'
    $hasGit = Test-Path -LiteralPath $gitDirectory

    if ($hasGit) {
        $gitCommand = Get-Command git -ErrorAction SilentlyContinue
        if (-not $gitCommand) {
            Add-Error "'.git' exists but the 'git' command was not found; cannot audit the staged/tracked tree."
            $script:HasGitCheckout = $true
            return $result
        }

        Push-Location -LiteralPath $Root
        try {
            $gitCandidates = & git -c core.quotepath=false ls-files --cached --others --exclude-standard
            if ($LASTEXITCODE -ne 0) {
                Add-Error 'git ls-files failed; cannot determine which files would be published.'
                return $result
            }
            foreach ($line in $gitCandidates) {
                if (-not [string]::IsNullOrWhiteSpace($line)) {
                    $result.Add((Normalize-RelativePath $line)) | Out-Null
                }
            }

            $tracked = & git -c core.quotepath=false ls-files --cached
            if ($LASTEXITCODE -ne 0) {
                Add-Error 'git ls-files --cached failed.'
            } else {
                foreach ($line in $tracked) {
                    if ([string]::IsNullOrWhiteSpace($line)) { continue }
                    $relative = Normalize-RelativePath $line
                    $reason = Get-ForbiddenPathReason $relative
                    if ($reason) {
                        Add-Error "Tracked/staged in Git despite policy ($reason). Remove it with 'git rm --cached' and rewrite history if it was ever committed."
                    }
                }
            }

            & git rev-parse --verify --quiet HEAD *> $null
            if ($LASTEXITCODE -eq 0) {
                $historyPaths = & git -c core.quotepath=false log --all --pretty=format: --name-only
                $seen = @{}
                foreach ($line in $historyPaths) {
                    if ([string]::IsNullOrWhiteSpace($line)) { continue }
                    $relative = Normalize-RelativePath $line
                    if ($seen.ContainsKey($relative)) { continue }
                    $seen[$relative] = $true
                    $reason = Get-ForbiddenPathReason $relative
                    if ($reason) {
                        if ($reason -match 'binary/archive/image extension|local-only vendor/artwork asset|private working material') {
                            Add-Error "Forbidden path exists in Git history ($reason). Do not push this history; create a clean history from the reviewed tree."
                        }
                    }
                }
            } else {
                Add-Warning 'Git repository is initialized but has no commits yet; history check skipped.'
            }
        } finally {
            Pop-Location
        }

        $script:HasGitCheckout = $true
    } else {
        $script:HasGitCheckout = $false
        $allFiles = Get-ChildItem -LiteralPath $Root -Recurse -File -Force
        foreach ($file in $allFiles) {
            $relative = Normalize-RelativePath $file.FullName.Substring($Root.Length)
            if ($relative -match '^(\.git/|bin/|obj/|publish/|NuGet/|\.dotnet-home/|_private/)') {
                continue
            }
            if ($relative -eq 'PROJECT_PLAN.md') {
                continue
            }
            if ($relative -match '^ui-[^/]+\.(png|jpe?g|webp|bmp|gif)$') {
                continue
            }
            if ($relative -match '^assets/' -and $relative -ne 'assets/README.md') {
                continue
            }
            $result.Add($relative) | Out-Null
        }
    }

    return $result
}

$requestedRoot = $RepoRoot
if ([string]::IsNullOrWhiteSpace($requestedRoot)) { $requestedRoot = $Path }
if ([string]::IsNullOrWhiteSpace($requestedRoot)) {
    if (-not [string]::IsNullOrWhiteSpace($PSScriptRoot)) {
        $requestedRoot = Split-Path -Parent $PSScriptRoot
    } elseif ($MyInvocation.MyCommand.Path) {
        $requestedRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
    } elseif (Test-Path -LiteralPath (Join-Path (Get-Location).Path 'tools\Preflight-PublicRepo.ps1')) {
        $requestedRoot = (Get-Location).Path
    } else {
        Write-Error 'Could not determine the repository root. Run this script from the repository root or pass -RepoRoot.'
        exit 2
    }
}

if (-not (Test-Path -LiteralPath $requestedRoot -PathType Container)) {
    Write-Error "Repository root not found: $requestedRoot"
    exit 2
}

$root = (Resolve-Path -LiteralPath $requestedRoot).Path.TrimEnd('\', '/')
Write-Host "Public repository preflight: $root" -ForegroundColor Cyan

$candidateList = Get-CandidateFiles $root
$candidateSet = @{}
foreach ($relative in $candidateList) {
    $candidateSet[$relative] = $true
}

if ($ListOnly) {
    Write-Host "`nCandidate files that would be published:" -ForegroundColor Cyan
    foreach ($relative in ($candidateList | Sort-Object)) {
        Write-Host "  $relative"
    }
    exit 0
}

if (-not $script:HasGitCheckout) {
    Add-Warning 'No .git directory was found. The working tree is checked, but Git history is not audited. Initialize Git only from this clean tree.'
}

if ($candidateList.Count -eq 0) {
    Add-Error 'No candidate public files were found.'
}

foreach ($relative in $candidateList) {
    $reason = Get-ForbiddenPathReason $relative
    if ($reason) {
        Add-Error "Candidate public file is forbidden ($reason)."
    }
}

$requiredFiles = @(
    '.gitignore',
    'LICENSE',
    'README.md',
    'CONTRIBUTING.md',
    'CLA.md',
    'COMMERCIAL_LICENSE.md',
    'TRADEMARKS.md',
    'THIRD_PARTY_NOTICES.md',
    'PROVENANCE.md',
    'assets/README.md',
    'docs/LICENSE_DECISION.md',
    'docs/PUBLICATION_CHECKLIST.md',
    'docs/LEGAL_REVIEW.md',
    'docs/third-party/system-management-8.0.0/LICENSE.TXT',
    'docs/third-party/system-management-8.0.0/THIRD-PARTY-NOTICES.TXT',
    'docs/third-party/system-codedom-8.0.0/LICENSE.TXT',
    'docs/third-party/system-codedom-8.0.0/THIRD-PARTY-NOTICES.TXT',
    'docs/third-party/dotnet-illink-8.0.34/LICENSE.TXT',
    'docs/third-party/dotnet-illink-8.0.34/THIRD-PARTY-NOTICES.TXT',
    'docs/third-party/dotnet-runtime-8.0.34/LICENSE.TXT',
    'docs/third-party/dotnet-runtime-8.0.34/THIRD-PARTY-NOTICES.TXT',
    'docs/third-party/dotnet-windowsdesktop-8.0.34/LICENSE.TXT'
)

foreach ($required in $requiredFiles) {
    $fullPath = Join-Path $root ($required -replace '/', '\')
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        Add-Error "Required public file is missing: $required"
        continue
    }
    if ((Get-Item -LiteralPath $fullPath).Length -eq 0) {
        Add-Error "Required public file is empty: $required"
    }
    if (-not $candidateSet.ContainsKey($required)) {
        Add-Error "Required public file would not be included by Git (check .gitignore): $required"
    }
}

$placeholderFiles = @(
    'LICENSE',
    'README.md',
    'CONTRIBUTING.md',
    'CLA.md',
    'COMMERCIAL_LICENSE.md',
    'TRADEMARKS.md',
    'THIRD_PARTY_NOTICES.md',
    'PROVENANCE.md',
    'assets/README.md',
    'docs/LICENSE_DECISION.md',
    'docs/PUBLICATION_CHECKLIST.md',
    'docs/LEGAL_REVIEW.md'
)

$placeholderPattern = '\{\{[A-Z0-9_]+\}\}'
foreach ($relative in $placeholderFiles) {
    $fullPath = Join-Path $root ($relative -replace '/', '\')
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { continue }
    $text = [System.IO.File]::ReadAllText($fullPath)
    $matches = [regex]::Matches($text, $placeholderPattern)
    if ($matches.Count -gt 0) {
        $values = @($matches | ForEach-Object { $_.Value } | Sort-Object -Unique) -join ', '
        Add-Error "Unfilled placeholder(s) in $relative`: $values"
    }
}

$secretPatterns = @(
    @{ Name = 'private key block'; Regex = '-----BEGIN (?:RSA |EC |OPENSSH |DSA |ENCRYPTED )?PRIVATE KEY-----' },
    @{ Name = 'AWS access key'; Regex = '(?<![A-Z0-9])AKIA[0-9A-Z]{16}(?![A-Z0-9])' },
    @{ Name = 'GitHub classic token'; Regex = '\bgh[pousr]_[A-Za-z0-9]{36}\b' },
    @{ Name = 'GitHub fine-grained token'; Regex = '\bgithub_pat_[A-Za-z0-9_]{20,}\b' },
    @{ Name = 'Slack token'; Regex = '\bxox[baprs]-[A-Za-z0-9-]{10,}\b' },
    @{ Name = 'OpenAI-style secret key'; Regex = '\bsk-(?:proj-)?[A-Za-z0-9_-]{20,}\b' },
    @{ Name = 'Google API key'; Regex = 'AIza[0-9A-Za-z_-]{35}' }
)

$personalPathPattern = '[A-Za-z]:\\(?:Users|Documents and Settings)\\'
$vendorMentionPattern = '(?i)SteelSeries|Blizzard|BSteelLink|World of Warcraft'
$personalPathRegex = [regex]::new($personalPathPattern, [System.Text.RegularExpressions.RegexOptions]::Compiled)
$vendorMentionRegex = [regex]::new($vendorMentionPattern, [System.Text.RegularExpressions.RegexOptions]::Compiled)
$vendorMentionSeen = $false

foreach ($relative in $candidateList) {
    $reason = Get-ForbiddenPathReason $relative
    if ($reason) { continue }
    $fullPath = Join-Path $root ($relative -replace '/', '\')
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { continue }

    try {
        $text = [System.IO.File]::ReadAllText($fullPath)
    } catch {
        Add-Warning "Could not read $relative as text for content scan: $($_.Exception.Message)"
        continue
    }

    foreach ($pattern in $secretPatterns) {
        if ([regex]::IsMatch($text, $pattern.Regex)) {
            Add-Error "Possible secret ($($pattern.Name)) detected in $relative. Remove it and rotate the credential if it was ever exposed."
        }
    }

    if ($personalPathRegex.IsMatch($text)) {
        Add-Error "Absolute personal Windows path found in $relative. Replace it with a placeholder or relative path."
    }

    if ($vendorMentionRegex.IsMatch($text)) {
        $vendorMentionSeen = $true
    }
}

if ($vendorMentionSeen) {
    Add-Warning 'Vendor names and interop references remain in public source/docs. Complete the legal review in docs/LEGAL_REVIEW.md; this script cannot clear vendor-contract, trademark, or reverse-engineering risk.'
}

if ($errors.Count -gt 0) {
    Write-Host "`nBLOCKED: $($errors.Count) error(s) must be fixed before publication." -ForegroundColor Red
    foreach ($item in $errors) {
        Write-Host "  ERROR: $item" -ForegroundColor Red
    }
} else {
    Write-Host 'PASS: No automated publication blockers were found.' -ForegroundColor Green
}

if ($warnings.Count -gt 0) {
    Write-Host "`nWarnings/review notes:" -ForegroundColor Yellow
    foreach ($item in $warnings) {
        Write-Host "  WARN: $item" -ForegroundColor Yellow
    }
}

Write-Host "`nReminder: this preflight checks hygiene only. It does not replace secret scanning of full history, third-party license review, or legal advice." -ForegroundColor DarkGray

if ($errors.Count -gt 0) { exit 1 }
exit 0
