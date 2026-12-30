param([IO.Compression.ZipArchive]$Archive, [string]$OutputPath)
$ErrorActionPreference='Stop'
# Scoped mode uses only six domain/voice sections. Full profiles are
# extracted separately below. Neither mode executes the batch scripts.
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
# Expand the upstream default options, without invoking cmd.exe or service.bat.
$original = [ordered]@{}
foreach($entry in $Archive.Entries | Sort-Object Name) {
    if ($entry.Name -cnotmatch '^general(?: \(([A-Z0-9 ]+)\))?\.bat$') {continue}
    $name = if ($Matches[1]) {$Matches[1]} else {'GENERAL'}
    $reader=[IO.StreamReader]::new($entry.Open())
    try { $source=$reader.ReadToEnd() -replace '\^\s*',' ' } finally { $reader.Dispose() }
    $source=$source.Substring($source.IndexOf('--wf-tcp-out='))
    $source=$source.Replace('%GameFilterTCP%','12').Replace('%GameFilterUDP%','12')
    $source=$source.Replace('%LUA%','..\lua\').Replace('%LISTS%','..\lists\')
    $source=$source.Replace('%YoutubeWSOptions%','--wf-tcp-empty=1 --ipcache-hostname=1 --lua-init=@..\lua\wssize-compensate.lua --lua-init=@..\lua\wssize-retry.lua')
    $source=$source.Replace('%YoutubeWSProfile%','--name=GooglevideoWS --filter-tcp=443 --hostlist-domains=googlevideo.com --payload=all --in-range=-s1 --lua-desync=wssize_first_retry --lua-desync=wssize_compensate --in-range=x --lua-desync=wssize:wsize=1:scale=1 --payload=tls_client_hello --lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero --new')
    $original[$name]=@(foreach($arg in $source.Trim() -split '\s+(?=--)'){
        $value=$arg.Replace('"','')
        if($value -match '-user\.txt$'){continue} # empty user lists in the upstream defaults
        if($value -notmatch '^--[a-z0-9-]+(=[a-zA-Z0-9_.,=+@:\\() -]+)?$'){throw "Unexpected option $name $value"}
        $value
    })
}
[IO.File]::WriteAllText((Join-Path (Split-Path $OutputPath) 'original.json'),($original | ConvertTo-Json -Depth 4),[Text.UTF8Encoding]::new($false))
