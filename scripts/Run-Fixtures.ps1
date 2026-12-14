<#
.SYNOPSIS
Runs the editor fixtures strictly serially through an existing Unity editor bridge.
.DESCRIPTION
Every fixture is a snippet under tests/fixtures/ (a C# method body; see scripts/Invoke-Bridge.ps1 for the
@@REPO@@, @@BIN@@, @@OUT@@, @@SPT@@ placeholders). It loads the Release build of the plugin from
src/FuckThisEngine/bin/Release/netstandard2.1, so build first (dotnet build FuckThisEngine.slnx -c Release).
Groups: 'safe' runs in paused Edit mode and only reads (it never saves, imports or deletes anything in the
Unity project). The runner never starts the editor, never enters Play, builds or installs.
Results go to artifacts/test-output/results-<time>.json; each response is also kept there.
-Filter selects fixtures by name (with or without .cs); names are exact, case-insensitive.
-NoDomainReload skips the script reload that makes the editor load the current build of the DLL
(a plugin DLL is loaded once per editor AppDomain).
#>
[CmdletBinding()]
param(
    [string[]]$Filter,
    [ValidateSet('safe')][string[]]$Include = @('safe'),
    [string]$UnityProject,
    [string]$SptInstallPath,
    [switch]$NoDomainReload
)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$repoSlash = $repo.Replace('\', '/').TrimEnd('/')
# name | Editor-state group | exact success marker
$definitions = @'
GunshotBankRepairFixture|safe|GUNSHOT_BANK_REPAIR_PASS
'@
$fixtures = @($definitions -split '\r?\n' | Where-Object { $_ } | ForEach-Object {
    $fields = $_.Split('|')
    [pscustomobject]@{ Name = $fields[0]; Group = $fields[1]; Marker = $fields[2] }
})
$names = @($Filter | Where-Object { $_ } | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
foreach ($name in $names) {
    if ($name -notin $fixtures.Name) { throw "Unknown fixture '$name'." }
}
$selected = @($fixtures | Where-Object { $_.Group -in $Include -and ($names.Count -eq 0 -or $_.Name -in $names) })
if ($selected.Count -eq 0) { throw 'No fixtures selected. Check -Filter and -Include.' }
$out = Join-Path $repo 'artifacts/test-output'
[IO.Directory]::CreateDirectory($out) | Out-Null
$resultPath = Join-Path $out ('results-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fffffff') + '.json')
$bridge = Join-Path $PSScriptRoot 'Invoke-Bridge.ps1'
$bridgeArgs = @{
    Replace = @{
        REPO = $repoSlash
        BIN = "$repoSlash/src/FuckThisEngine/bin/Release/netstandard2.1"
        OUT = "$repoSlash/artifacts/test-output"
    }
}
foreach ($name in @('UnityProject', 'SptInstallPath')) {
    if ($PSBoundParameters.ContainsKey($name)) { $bridgeArgs[$name] = $PSBoundParameters[$name] }
}
if (-not (Test-Path -LiteralPath (Join-Path $repo 'src/FuckThisEngine/bin/Release/netstandard2.1/FuckThisEngine.dll'))) {
    throw 'Release build of FuckThisEngine.dll not found; run dotnet build FuckThisEngine.slnx -c Release first.'
}
# The plugin DLL is loaded by bytes into the editor's AppDomain; reload scripts first so every run tests the current build.
if (-not $NoDomainReload) {
    $reloadSnippet = Join-Path $out 'reload-domain.cs'
    $pingSnippet = Join-Path $out 'ping-domain.cs'
    [IO.File]::WriteAllText($reloadSnippet, 'if(EditorApplication.isPlaying)return "playing";EditorUtility.RequestScriptReload();return "reload requested";')
    [IO.File]::WriteAllText($pingSnippet, 'return EditorApplication.isCompiling||EditorApplication.isUpdating?"busy":"ready";')
    $reload = (& $bridge -Snippet $reloadSnippet @bridgeArgs | Out-String).Trim()
    if ($reload -eq 'reload requested') {
        Start-Sleep -Seconds 5
        $ready = $false
        for ($attempt = 0; $attempt -lt 60 -and -not $ready; $attempt++) {
            try { $ready = ((& $bridge -Snippet $pingSnippet @bridgeArgs | Out-String).Trim() -eq 'ready') } catch { }
            if (-not $ready) { Start-Sleep -Seconds 2 }
        }
        if (-not $ready) { throw 'Editor bridge did not return after the script reload.' }
    } else { Write-Warning 'Editor is playing; no domain reload.' }
}
$results = [Collections.Generic.List[object]]::new()
foreach ($fixture in $selected) {
    $started = [DateTime]::UtcNow
    $outcome = 'FAIL'
    $detail = ''
    $response = ''
    try {
        $snippet = Join-Path $repo ('tests/fixtures/' + $fixture.Name + '.cs')
        $response = (& $bridge -Snippet $snippet @bridgeArgs | Out-String).Trim()
        if ($response -match ('(?<![A-Z0-9_])' + [regex]::Escape($fixture.Marker) + '(?![A-Z0-9_])')) { $outcome = 'PASS' }
        else { $detail = 'Missing success marker.' }
    } catch {
        $detail = $_.Exception.Message
    }
    $results.Add([pscustomobject]@{
        Fixture = $fixture.Name; Group = $fixture.Group; Result = $outcome; Marker = $fixture.Marker
        StartedUtc = $started.ToString('o'); DurationSeconds = ([DateTime]::UtcNow - $started).TotalSeconds
        Detail = $detail; Response = $response
    })
}
[pscustomobject]@{ CreatedUtc = [DateTime]::UtcNow.ToString('o'); Groups = @($Include); Results = @($results.ToArray()) } |
    ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath -Encoding UTF8
$results | Format-Table Fixture, Group, Result, DurationSeconds, Detail -AutoSize | Out-Host
Write-Host "Results: $resultPath"
if (@($results | Where-Object { $_.Result -eq 'FAIL' }).Count -gt 0) { exit 1 }
exit 0
