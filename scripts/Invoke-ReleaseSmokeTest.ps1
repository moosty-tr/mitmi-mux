#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$ProjectPath = "src/Mitmi.Mux/Mitmi.Mux.csproj",
    [string]$SolutionPath = "MitmiMux.slnx",
    [string]$Configuration = "Release",
    [string]$RuntimeIdentifier = "win-x64",
    [string]$WorkingRoot,
    [switch]$KeepArtifacts
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Resolve-RepoPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$PathValue
    )

    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return [System.IO.Path]::GetFullPath($PathValue)
    }

    return [System.IO.Path]::GetFullPath((Join-Path $script:RepoRoot $PathValue))
}

function Invoke-Checked {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,
        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory
    )

    Push-Location $WorkingDirectory
    try {
        & $FilePath @Arguments
        if ($LASTEXITCODE -ne 0) {
            throw "Command failed with exit code $LASTEXITCODE`: $FilePath $($Arguments -join ' ')"
        }
    }
    finally {
        Pop-Location
    }
}

function Invoke-SmokeProcess {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name,
        [Parameter(Mandatory = $true)]
        [string]$FilePath,
        [string[]]$Arguments = @(),
        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory,
        [int]$ExpectedExitCode = 0,
        [string[]]$ExpectedOutput = @()
    )

    Write-Host "==> $Name"
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $FilePath
    $startInfo.WorkingDirectory = $WorkingDirectory
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true
    $startInfo.Arguments = ($Arguments | ForEach-Object {
        if ($_ -match '\s|"') {
            '"' + $_.Replace('"', '\"') + '"'
        }
        else {
            $_
        }
    }) -join ' '

    $process = [System.Diagnostics.Process]::Start($startInfo)
    if ($null -eq $process) {
        throw "Failed to start $Name."
    }

    $stdout = $process.StandardOutput.ReadToEnd()
    $stderr = $process.StandardError.ReadToEnd()
    $process.WaitForExit()
    $exitCode = $process.ExitCode
    $outputText = (($stdout, $stderr) -join [Environment]::NewLine).Trim()
    if ($outputText.Length -gt 0) {
        Write-Host $outputText
    }

    if ($exitCode -ne $ExpectedExitCode) {
        throw "$Name exited with $exitCode; expected $ExpectedExitCode."
    }

    foreach ($expected in $ExpectedOutput) {
        if (!$outputText.Contains($expected)) {
            throw "$Name did not contain expected text '$expected'."
        }
    }
}

$script:RepoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$resolvedProjectPath = Resolve-RepoPath $ProjectPath
$resolvedSolutionPath = Resolve-RepoPath $SolutionPath
$hasProvidedWorkingRoot = $PSBoundParameters.ContainsKey("WorkingRoot") -and ![string]::IsNullOrWhiteSpace($WorkingRoot)

if ($hasProvidedWorkingRoot) {
    $workingRootPath = [System.IO.Path]::GetFullPath($WorkingRoot)
}
else {
    $workingRootPath = Join-Path ([System.IO.Path]::GetTempPath()) ("mitmi-mux-release-smoke-" + [Guid]::NewGuid().ToString("N"))
}

if (Test-Path -LiteralPath $workingRootPath) {
    $existingChild = Get-ChildItem -LiteralPath $workingRootPath -Force | Select-Object -First 1
    if ($existingChild) {
        throw "Working root '$workingRootPath' must be empty."
    }
}
else {
    New-Item -ItemType Directory -Path $workingRootPath | Out-Null
}

$publishDirectory = Join-Path $workingRootPath "publish"
$runDirectory = Join-Path $workingRootPath "run"
New-Item -ItemType Directory -Path $publishDirectory, $runDirectory | Out-Null

$succeeded = $false
try {
    Invoke-Checked "dotnet" @("build", $resolvedSolutionPath, "--configuration", $Configuration) $script:RepoRoot
    Invoke-Checked "dotnet" @("test", $resolvedSolutionPath, "--configuration", $Configuration, "--no-build") $script:RepoRoot
    Invoke-Checked `
        "dotnet" `
        @("publish", $resolvedProjectPath, "--configuration", $Configuration, "--runtime", $RuntimeIdentifier, "--self-contained", "false", "--output", $publishDirectory) `
        $script:RepoRoot

    $executablePath = Join-Path $publishDirectory "mitmi-mux.exe"
    if (!(Test-Path -LiteralPath $executablePath)) {
        throw "Published mitmi-mux executable was not found in '$publishDirectory'."
    }

    Invoke-SmokeProcess `
        -Name "published --help" `
        -FilePath $executablePath `
        -Arguments @("--help") `
        -WorkingDirectory $runDirectory `
        -ExpectedOutput @("Usage:", "mitmi-mux [--config <path>]")

    Invoke-SmokeProcess `
        -Name "published missing config" `
        -FilePath $executablePath `
        -Arguments @("--config", (Join-Path $runDirectory "missing.json")) `
        -WorkingDirectory $runDirectory `
        -ExpectedExitCode 2 `
        -ExpectedOutput @("Unable to load configuration")

    $succeeded = $true
    Write-Host "Release smoke test passed."
    if ($KeepArtifacts -or $hasProvidedWorkingRoot) {
        Write-Host "Artifacts: $workingRootPath"
    }
}
finally {
    if ($succeeded -and !$KeepArtifacts -and !$hasProvidedWorkingRoot) {
        $tempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
        $resolvedWorkingRoot = [System.IO.Path]::GetFullPath($workingRootPath)
        $leafName = Split-Path -Path $resolvedWorkingRoot -Leaf
        if ($resolvedWorkingRoot.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and $leafName.StartsWith("mitmi-mux-release-smoke-", [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolvedWorkingRoot -Recurse -Force
        }
    }

    if (!$succeeded) {
        Write-Warning "Release smoke artifacts were left at '$workingRootPath'."
    }
}
