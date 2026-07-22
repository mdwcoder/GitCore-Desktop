param([Parameter(Mandatory = $true)][string]$Version)

$ErrorActionPreference = 'Stop'
$publishDirectory = "artifacts/publish/GitCoreDesktop-$Version-win-x64"
New-Item -ItemType Directory -Force -Path $publishDirectory | Out-Null
dotnet publish src/CoreUtils.GitCore.App/CoreUtils.GitCore.App.csproj -c Release -r win-x64 --self-contained true -o $publishDirectory
Compress-Archive -Path $publishDirectory -DestinationPath "artifacts/GitCoreDesktop-$Version-win-x64.zip" -Force
