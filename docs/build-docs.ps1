# Builds and serves the documentation site locally with DocFX.
# Usage:  .\docs\build-docs.ps1
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot

# DocFX at the version pinned in .config/dotnet-tools.json, the one CI uses.
# The tool manifest is found from the repository, and the caller's folder is left as it was.
Push-Location (Split-Path $here -Parent)
try {
    dotnet tool restore

    # The menu links to the diagram pages, which are not committed.
    python "$here\diagrams\build.py" --site "$here\diagrams"

    Write-Host "==> Building docs and serving at http://localhost:8080 ..." -ForegroundColor Cyan
    dotnet docfx "$here\docfx.json" --serve
}
finally {
    Pop-Location
}
