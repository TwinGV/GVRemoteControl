$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $scriptDir
try {
    $outputDir = Join-Path $scriptDir "ReleaseBuild"
    if (Test-Path $outputDir) {
        Write-Host "Cleaning existing output folder: $outputDir"
        Remove-Item -Path $outputDir -Recurse -Force
    }

    Write-Host "Publishing GVRemoteControl (win-x64, single-file, self-contained) -> $outputDir"

    dotnet publish ".\GVRemoteControl.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PlatformTarget=x64 `
        -p:PublishSingleFile=true `
        -p:IncludeAllContentForSelfExtract=true `
        -p:PublishTrimmed=false `
        -o $outputDir

    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    Write-Host "Done! Published files in $outputDir"
}
finally {
    Pop-Location
}
