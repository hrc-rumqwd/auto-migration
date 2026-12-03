param(
    [string]$FilePath = "migrations/postgres/versioned/V001__init_core_tables.sql"
)

$resolvedPath = Resolve-Path $FilePath
$content = [IO.File]::ReadAllText($resolvedPath, [Text.Encoding]::UTF8).Replace("`r`n", "`n").TrimEnd()
$bytes = [Text.Encoding]::UTF8.GetBytes($content)
$sha256 = [Security.Cryptography.SHA256]::Create()
try {
    $hash = [BitConverter]::ToString($sha256.ComputeHash($bytes)).Replace("-", "").ToLower()
} finally {
    $sha256.Dispose()
}

$folder = Split-Path (Split-Path $resolvedPath -Parent) -Leaf
$fileName = Split-Path $resolvedPath -Leaf
$scriptName = "$folder/$fileName"

Write-Output "SHA-256 : $hash"
Write-Output "SQL     : UPDATE schema_migration_history SET checksum_sha256 = '$hash' WHERE script_name = '$scriptName';"