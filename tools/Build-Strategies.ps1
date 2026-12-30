param([IO.Compression.ZipArchive]$Archive, [string]$OutputPath)
$ErrorActionPreference='Stop'
# Only the six domain/voice sections are used. Moonlithe supplies all ports,
# paths, targets and exclusions. No script, game, IP-wide or unknown UDP rules.
$strategies = foreach ($entry in $Archive.Entries | Sort-Object Name) {
    if ($entry.Name -cnotmatch '^general(?: \(([A-Z0-9 ]+)\))?\.bat$') {continue}
    $name = if ($Matches[1]) {$Matches[1]} else {'GENERAL'}
    $reader=[IO.StreamReader]::new($entry.Open())
    try { $source=$reader.ReadToEnd() -replace '\^\s*',' ' } finally { $reader.Dispose() }
    $profile=[ordered]@{Name=$name}
    if ($source -match '--blob=zero4:(0x[0-9A-F]+)') { $profile.Zero=$Matches[1] }
    foreach ($section in $source -split '--new') {
        if ($section -cnotmatch '--name="(Domain Quic|Discord Voice|Discord Media|Googlevideo|Youtube|Domain TLS)"') {continue}
        $key=$Matches[1].Replace(' ','')
        $actions=foreach ($token in $section.Trim() -split '\s+') {
            if ($token -ceq '--payload=unknown') {break}
            if ($token -cmatch '^--(lua-desync|payload|out-range)=') {
                if ($token -cnotmatch '^--[a-z-]+=[a-zA-Z0-9:,._+=-]+$') {throw "Unexpected action in $name"}
                $token
            }
        }
        if (!$actions -or $profile.Contains($key)) {throw "Unexpected section $key in $name"}
        $profile[$key]=@($actions)
    }
    if (!$profile.DomainQuic -or !$profile.DiscordVoice -or !$profile.DomainTLS) {throw "Incomplete strategy $name"}
    $profile
}
if ($strategies.Count -ne 24) {throw 'Expected 24 strategies from Flowseal 2.0.0'}
[IO.File]::WriteAllText($OutputPath, ($strategies | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
