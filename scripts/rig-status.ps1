[CmdletBinding()]
param([switch]$Json)

# Answers "is the rig up?" without moving anything: ICMP, camera HTTP, a VISCA position inquiry,
# the ATEM control port, Companion's HTTP/websocket and the NDI runtime. See docs/agents/rig.md.

$ErrorActionPreference = 'SilentlyContinue'

$cameras = @(
    [pscustomobject]@{ Name = 'Cam-1';  Ip = '192.168.10.183' }
    [pscustomobject]@{ Name = 'Cam-2S'; Ip = '192.168.10.137' }
    [pscustomobject]@{ Name = 'Cam-3';  Ip = '192.168.10.149' }
    [pscustomobject]@{ Name = 'Cam-4';  Ip = '192.168.10.136' }
)
$atemIp = '192.168.10.159'
$companionIp = '192.168.10.101'
$ndiRuntime = 'C:\Program Files\NDI\NDI 6 Tools\Runtime\Processing.NDI.Lib.x64.dll'

function Test-TcpPort {
    param([string]$Address, [int]$Port, [int]$TimeoutMs = 700)
    $client = [System.Net.Sockets.TcpClient]::new()
    try {
        return $client.ConnectAsync($Address, $Port).Wait($TimeoutMs)
    } catch {
        return $false
    } finally {
        $client.Close()
    }
}

function Test-Icmp {
    param([string]$Address)
    return (Test-Connection -ComputerName $Address -Count 1 -Quiet)
}

function Test-ViscaInquiry {
    param([string]$Address, [int]$TimeoutMs = 400)
    $client = [System.Net.Sockets.UdpClient]::new()
    try {
        $client.Client.ReceiveTimeout = $TimeoutMs
        $packet = [byte[]](0x01, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00, 0x01, 0x81, 0x09, 0x06, 0x12, 0xFF)
        $target = [System.Net.IPEndPoint]::new([System.Net.IPAddress]::Parse($Address), 52381)
        [void]$client.Send($packet, $packet.Length, $target)
        $replyFrom = [System.Net.IPEndPoint]::new([System.Net.IPAddress]::Any, 0)
        $reply = $client.Receive([ref]$replyFrom)
        return ($null -ne $reply -and $reply.Length -gt 0)
    } catch {
        return $false
    } finally {
        $client.Close()
    }
}

$camerasUp = @()
foreach ($camera in $cameras) {
    $camera | Add-Member -NotePropertyName Icmp -NotePropertyValue (Test-Icmp $camera.Ip)
    $camera | Add-Member -NotePropertyName Http -NotePropertyValue (Test-TcpPort $camera.Ip 8080)
    $camera | Add-Member -NotePropertyName Visca -NotePropertyValue (Test-ViscaInquiry $camera.Ip)
    if ($camera.Visca) { $camerasUp += $camera.Name }
}

$atem = Test-TcpPort $atemIp 9910
$companionHttp = $false
try {
    $response = Invoke-WebRequest -Uri "http://${companionIp}:8000/" -UseBasicParsing -TimeoutSec 3
    $companionHttp = ($response.StatusCode -eq 200)
} catch {
    $companionHttp = $false
}
$companionSocket = Test-TcpPort $companionIp 16622
$ndi = Test-Path -LiteralPath $ndiRuntime

if ($Json) {
    [pscustomobject]@{
        checkedAt = (Get-Date).ToString('o')
        cameras = $cameras
        atem = [pscustomobject]@{ ip = $atemIp; tcp9910 = $atem }
        companion = [pscustomobject]@{ ip = $companionIp; http8000 = $companionHttp; socket16622 = $companionSocket }
        ndiRuntime = [pscustomobject]@{ path = $ndiRuntime; present = $ndi }
    } | ConvertTo-Json -Depth 4
    exit 0
}

foreach ($camera in $cameras) {
    '{0,-7} {1,-15} icmp={2,-3} http={3,-3} visca={4,-3}' -f $camera.Name, $camera.Ip, $camera.Icmp, $camera.Http, $camera.Visca
}
'{0,-7} {1,-15} tcp9910={2}' -f 'ATEM', $atemIp, $atem
'{0,-7} {1,-15} http8000={2} socket16622={3}' -f 'Compn', $companionIp, $companionHttp, $companionSocket
'{0,-7} {1}' -f 'NDI', $(if ($ndi) { "present ($ndiRuntime)" } else { 'not found' })

if ($camerasUp.Count -eq 4 -and $atem -and $companionHttp) {
    'rig: online'
} elseif ($camerasUp.Count -gt 0 -or $atem -or $companionHttp) {
    "rig: partial - cameras answering VISCA: $(if ($camerasUp.Count -gt 0) { $camerasUp -join ', ' } else { 'none' })"
} else {
    'rig: offline - no camera or ATEM answered; see docs/agents/rig.md'
}
exit 0
