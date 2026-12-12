$ErrorActionPreference = 'Stop'
$install = Join-Path $PSScriptRoot '../tools/Install-Local.ps1'

function pwsh {
    if (($args -contains '-AllowUncapturedSamplePaths') -ne $expected) {
        throw "Expected -AllowUncapturedSamplePaths: $expected, got: $args"
    }
    throw 'Reached build'
}

foreach ($expected in $true, $false) {
    $options = $expected ? @{} : @{ AllowUncapturedSamplePaths = $false }
    try { & $install @options }
    catch {
        if ($_.Exception.Message -ne 'Reached build') { throw }
        continue
    }
    throw 'Install did not call the build'
}
'PASS local install allows missing captures by default and honors an explicit refusal'
