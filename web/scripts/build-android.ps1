# Builds the signed release APK locally.
# Signing values come from an untracked env file (default: ~/.android/finwell/finwell-signing.env) with
# FINWELL_KEYSTORE_FILE, FINWELL_KEYSTORE_PASSWORD, FINWELL_KEY_ALIAS and FINWELL_KEY_PASSWORD.
param(
    [string]$SigningEnv = (Join-Path $HOME ".android/finwell/finwell-signing.env"),
    [string]$JavaHome = $env:FINWELL_ANDROID_JAVA_HOME
)
$ErrorActionPreference = "Stop"
if (-not (Test-Path $SigningEnv)) { throw "Signing env file not found: $SigningEnv" }
Get-Content $SigningEnv | Where-Object { $_ -match '^\s*([A-Z_]+)=(.*)$' } | ForEach-Object {
    [Environment]::SetEnvironmentVariable($Matches[1], $Matches[2], "Process")
}
# Android Gradle needs a standard JDK 17/21 (GraalVM's jlink fails on the Android JDK image).
if ($JavaHome) { $env:JAVA_HOME = $JavaHome }

$web = Split-Path $PSScriptRoot -Parent
Push-Location $web
try {
    npx cap sync android
    Push-Location android
    try {
        .\gradlew.bat assembleRelease --no-daemon
        if ($LASTEXITCODE -ne 0) { throw "Gradle build failed ($LASTEXITCODE)" }
    } finally { Pop-Location }
    $apk = Join-Path $web "android/app/build/outputs/apk/release/app-release.apk"
    Write-Host "APK: $apk"
} finally { Pop-Location }
