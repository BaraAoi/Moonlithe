#!/usr/bin/env bash
# Moonlithe • standalone Ubuntu 24.04 host, one WireGuard client. Run as root.
set -euo pipefail
umask 077
fail() { printf '%s\n' "$*" >&2; exit 1; }
endpoint=${1:-}
port=${2:-51820}
[[ "$endpoint" =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}$ ]] || fail 'Usage: sudo bash setup.sh PUBLIC_IPV4 [UDP_PORT]'
IFS=. read -r -a octets <<<"$endpoint"
for octet in "${octets[@]}"; do
    (( 10#$octet < 256 )) && [[ "$octet" == "$((10#$octet))" ]] || fail "Invalid IPv4"
done
[[ "$port" =~ ^[1-9][0-9]{0,4}$ ]] && (( port <= 65535 )) || fail "Invalid UDP port"
(( EUID == 0 )) || fail 'Run as root'
source /etc/os-release
[[ "$ID" == ubuntu && "$VERSION_ID" == 24.04 ]] || fail 'This script is for a clean Ubuntu 24.04 VPS.'
interface=moon0
server=/etc/wireguard/moon0.conf
client=/root/moonlithe.conf
sysfile=/etc/sysctl.d/85-moonlithe.conf
for item in "$server" "$client" "$sysfile"; do
    [[ ! -e "$item" && ! -L "$item" ]] || fail "Already exists: $item. No existing profiles will be replaced."
done
ip link show "$interface" &>/dev/null && fail 'moon0 is already in use'
[[ -z "$(ip -4 route show match 10.77.42.0/24 | grep -v '^default ' || true)" ]] || fail '10.77.42.0/24 overlaps another network'
[[ -z "$(ss -H -lun "sport = :$port")" ]] || fail 'UDP port in use'
wan=$(ip -4 route get 1.1.1.1 | awk 'NR==1 {for(i=1;i<=NF;i++) if($i=="dev"){print $(i+1);exit}}')
[[ "$wan" =~ ^[a-zA-Z0-9_.-]+$ ]] || fail 'Missing default IPv4 route'
export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y --no-install-recommends wireguard-tools iptables
install -d -m 0700 /etc/wireguard
temp=$(mktemp -d)
cleanup() {
    rm -f -- "$temp/server" "$temp/client" "$temp/psk"
    rmdir -- "$temp"
}
trap cleanup EXIT
wg genkey > "$temp/server"
wg genkey > "$temp/client"
wg genpsk > "$temp/psk"
server_public=$(wg pubkey < "$temp/server")
client_public=$(wg pubkey < "$temp/client")
cat > "$server" <<EOF
[Interface]
Address = 10.77.42.1/24
ListenPort = $port
PrivateKey = $(cat "$temp/server")
MTU = 1380
PostUp = iptables -w -I INPUT -i $wan -p udp --dport $port -j ACCEPT
PostUp = iptables -w -I FORWARD -i %i -o $wan -s 10.77.42.2/32 -j ACCEPT
PostUp = iptables -w -I FORWARD -i %i -d 169.254.0.0/16 -j DROP
PostUp = iptables -w -I FORWARD -i $wan -o %i -d 10.77.42.2/32 -m conntrack --ctstate RELATED,ESTABLISHED -j ACCEPT
PostUp = iptables -w -t nat -A POSTROUTING -o $wan -s 10.77.42.2/32 -j MASQUERADE
PostDown = iptables -w -t nat -D POSTROUTING -o $wan -s 10.77.42.2/32 -j MASQUERADE
PostDown = iptables -w -D FORWARD -i $wan -o %i -d 10.77.42.2/32 -m conntrack --ctstate RELATED,ESTABLISHED -j ACCEPT
PostDown = iptables -w -D FORWARD -i %i -d 169.254.0.0/16 -j DROP
PostDown = iptables -w -D FORWARD -i %i -o $wan -s 10.77.42.2/32 -j ACCEPT
PostDown = iptables -w -D INPUT -i $wan -p udp --dport $port -j ACCEPT

[Peer]
PublicKey = $client_public
PresharedKey = $(cat "$temp/psk")
AllowedIPs = 10.77.42.2/32
EOF
cat > "$client" <<EOF
[Interface]
Address = 10.77.42.2/32
PrivateKey = $(cat "$temp/client")
MTU = 1380

[Peer]
Endpoint = $endpoint:$port
PublicKey = $server_public
PresharedKey = $(cat "$temp/psk")
AllowedIPs = 0.0.0.0/0
PersistentKeepalive = 25
EOF
chmod 600 "$server" "$client"
wg-quick strip moon0 >/dev/null
old=$(sysctl -n net.ipv4.ip_forward)
printf '# Previous value: %s\nnet.ipv4.ip_forward=1\n' "$old" > "$sysfile"
sysctl -p "$sysfile"
if ! systemctl enable --now wg-quick@moon0; then
    systemctl disable --now wg-quick@moon0 || true
    sysctl -w "net.ipv4.ip_forward=$old"
    printf '# Driver startup failed. Previous ip_forward=%s\n' "$old" > "$sysfile"
    fail 'Startup failed. Inspect journalctl -u wg-quick@moon0 locally and check firewall rules. Profiles retained for recovery.'
fi
printf 'WireGuard started on %s:%s/UDP. Download %s by SCP. Keep it private.\n' "$endpoint" "$port" "$client"
