param(
    [Parameter(Mandatory=$true)][string]$YamlPath,
    [string]$SchemaPath
)

$ErrorActionPreference = 'Stop'
try {
    if (-not $SchemaPath) { $SchemaPath = Join-Path $PSScriptRoot '..\tests\BuildZync.Application.Tests\ContractFixtures\google-attempt.schema.json' }
    $yaml = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $YamlPath).Path)
    $schema = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $SchemaPath).Path) | ConvertFrom-Json
    $match = [regex]::Match($yaml, '(?ms)^    GoogleAttemptRequest:\r?\n(?<body>.*?)(?=^    GoogleAttemptReceipt:)')
    if (-not $match.Success) { throw 'GoogleAttemptRequest component missing or duplicated boundary.' }
    $body = $match.Groups['body'].Value
    $fields = [regex]::Matches($body, '(?m)^        ([A-Za-z][A-Za-z0-9]*):\r?$')
    $names = @($fields | ForEach-Object { $_.Groups[1].Value })
    $localNames = @($schema.properties.PSObject.Properties.Name)
    if (@(Compare-Object $names $localNames).Count -ne 0) { throw 'Field names drifted.' }
    $required = @([regex]::Matches($body, '(?m)^      - ([A-Za-z][A-Za-z0-9]*)\r?$') | ForEach-Object { $_.Groups[1].Value })
    if (@(Compare-Object $required @($schema.required)).Count -ne 0) { throw 'Required fields drifted.' }
    if ($body -notmatch '(?m)^      additionalProperties: false\r?$' -or $schema.additionalProperties -ne $false) { throw 'Unknown-field policy drifted.' }
    foreach ($name in $names) {
        $field = [regex]::Match($body, '(?ms)^        ' + [regex]::Escape($name) + ':\r?\n(?<body>.*?)(?=^        [A-Za-z][A-Za-z0-9]*:|^      additionalProperties:)')
        if (-not $field.Success) { throw "Missing field $name." }
        $type = [regex]::Match($field.Groups['body'].Value, '(?m)^          type: ([A-Za-z]+)\r?$')
        if (-not $type.Success -or $type.Groups[1].Value -ne $schema.properties.$name.type) { throw "Type drifted: $name." }
        if ($field.Groups['body'].Value -match '(?m)^          nullable:|^          - null\r?$') { throw "Nullability drifted: $name." }
        $values = @([regex]::Matches($field.Groups['body'].Value, '(?m)^          - ([A-Za-z0-9_]+)\r?$') | ForEach-Object { $_.Groups[1].Value })
        $localValues = @($schema.properties.$name.enum | Where-Object { $_ -ne $null })
        if (@(Compare-Object $values $localValues).Count -ne 0) { throw "Enum drifted: $name." }
    }
    Write-Output 'PASS: GoogleAttemptRequest source and checked-in schema agree on fields, requiredness, types, enums, nullability, and unknown-field policy.'
    exit 0
} catch {
    Write-Error ('OpenAPI source sync FAILED: ' + $_.Exception.Message)
    exit 1
}
