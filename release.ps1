<#
  Publishes a new version: bumps <Version> in PCSpace.csproj, commits, tags vX.Y.Z and pushes.
  GitHub Actions then builds PCSpace.exe and creates the release; installed copies pick it up
  through auto-update (or the "Check for updates" button).

  .\release.ps1 1.1.0
#>
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (git status --porcelain) { throw 'Commit or stash your changes first.' }
if (git tag --list "v$Version") { throw "Tag v$Version already exists." }

$csproj = 'PCSpace\PCSpace.csproj'
$text = Get-Content $csproj -Raw
if ($text -match '<UpdateRepo>OWNER/') { throw 'Set <UpdateRepo> in PCSpace.csproj to your GitHub owner/repo first.' }
$text = $text -replace '<Version>[^<]*</Version>', "<Version>$Version</Version>"
[IO.File]::WriteAllText((Resolve-Path $csproj), $text)

dotnet build $csproj -c Release --nologo -v q
if ($LASTEXITCODE) { throw 'Build failed.' }

git add $csproj
git commit -m "Release v$Version"
git tag "v$Version"
git push
git push origin "v$Version"
Write-Host "v$Version pushed. GitHub Actions is building the release." -ForegroundColor Green
