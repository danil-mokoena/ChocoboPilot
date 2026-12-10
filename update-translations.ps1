# Regenerates Localization/*.json from translations.json (rows: pt-BR key, en, ja, de, fr, es). Run with pwsh 7.
$ErrorActionPreference = 'Stop'
$rows = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'translations.json') -Raw -Encoding utf8 | ConvertFrom-Json
$codes = 'pt-BR', 'en', 'ja', 'de', 'fr', 'es'
$utf8 = [Text.UTF8Encoding]::new($false)
for ($c = 0; $c -lt $codes.Count; $c++) {
    # Keys are case-sensitive ("CORRIDA" and "Corrida" are different strings).
    $map = [System.Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
    foreach ($row in $rows) {
        if ($row.Count -ne 6) { throw "Row needs 6 columns: $($row[0])" }
        if ($map.Contains($row[0])) { throw "Duplicate key: $($row[0])" }
        $map[$row[0]] = $row[$c]
    }
    $json = $map | ConvertTo-Json -Depth 2
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot "src/ChocoboPilot/Localization/$($codes[$c]).json"), $json + "`n", $utf8)
}
"$($rows.Count) keys written for $($codes -join ', ')"
