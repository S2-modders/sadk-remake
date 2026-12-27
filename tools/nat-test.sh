#!/usr/bin/env bash
# The connection ladder through real NATs (docs/development.md "The ladder through NATs"), without root and without a network:
#
#   tools/nat-test.sh [-c <configuration>] [-o <folder>] [--ticks <n>] [--cut] [case ...]
#
#   punch    each behind an ordinary NAT that keeps a port's number: a joiner that does not meet the host at the rendezvous is
#            shut out; one that does comes in, at the listed address (Direct: the host's punch opened that very port) or Punched
#   port     the same with a host's router that gives the port another number, so the listed address is dead: Punched
#   relay    both behind symmetric NATs (another port for every destination): Relayed
#   lan      both behind one NAT, which leads no one back in: the host's own address (Lan)
#   forward  the host's port forwarded at its router, the joiner behind a symmetric NAT: Direct
#
# Each case (all when none is named, about a minute) builds its network of kernel namespaces, a machine each for the host, the
# joiner, their routers and the lobby, runs the lobby's rendezvous (tools/local-lobby.py --rendezvous, a copy of a
# sadk-resurrected checkout's) and two headless players that play a match over the ladder, and checks the way the joiner came in
# and that both ended in sync. The namespaces have no way out of the machine and are gone with the case.
# --cut: the joiner hears nothing for 12 seconds in the match, so its connection ends and it comes back the way it came in.
# Per case the folder (default: a new one below the temporary folder) gets <case>.txt, what the players and the lobby said.
# Exit code: 0 all passed, 1 a case failed, 77 skipped (no unprivileged namespaces, no nft, no lobby, no build or no game data).
set -euo pipefail
export PATH=$PATH:/usr/sbin:/sbin
repo=$(cd "$(dirname "$0")/.." && pwd)

# ---- inside: one case in its own namespaces ----
if [[ ${1:-} == --inside ]]; then
  name=$2 out=$3 dll=$4 ticks=$5 cut=$6
  game=7 port=5479
  mount -t tmpfs none /run && mkdir -p /run/netns
  for n in lobby routerA routerB hostpc joinpc; do ip netns add "$n"; ip -n "$n" link set lo up; done
  link() {  # <device> <namespace> <address> <device> <namespace> <address>
    ip link add "$1" netns "$2" type veth peer name "$4" netns "$5"
    ip -n "$2" addr add "$3" dev "$1"; ip -n "$2" link set "$1" up
    ip -n "$5" addr add "$6" dev "$4"; ip -n "$5" link set "$4" up
  }
  # the lobby's machine stands for the internet between the routers (documentation addresses, RFC 5737)
  link p0 lobby 203.0.113.1/25 wan routerA 203.0.113.2/25
  link p1 lobby 203.0.113.129/25 wan routerB 203.0.113.130/25
  ip -n routerA route add default via 203.0.113.1
  ip -n routerB route add default via 203.0.113.129
  if [[ $name == lan ]]; then
    # both machines on routerA's network, a switch between them
    ip -n routerA link add name switch0 type bridge; ip -n routerA addr add 192.168.10.1/24 dev switch0; ip -n routerA link set dev switch0 up
    for m in hostpc:2 joinpc:3; do
      ip link add name "port${m#*:}" netns routerA type veth peer name eth0 netns "${m%:*}"
      ip -n routerA link set dev "port${m#*:}" master switch0 up
      ip -n "${m%:*}" addr add "192.168.10.${m#*:}/24" dev eth0; ip -n "${m%:*}" link set eth0 up
      ip -n "${m%:*}" route add default via 192.168.10.1
    done
  else
    link lan routerA 192.168.10.1/24 eth0 hostpc 192.168.10.2/24
    link lan routerB 192.168.20.1/24 eth0 joinpc 192.168.20.2/24
    ip -n hostpc route add default via 192.168.10.1
    ip -n joinpc route add default via 192.168.20.1
  fi
  for n in lobby routerA routerB; do ip netns exec "$n" sh -c 'echo 1 > /proc/sys/net/ipv4/ip_forward'; done
  # a home router: its machines go out under its address, nothing new comes in. New datagrams are dropped at the router itself too
  # (input): a socket's own entry in the connection table would take the port the punch needs.
  nat() {  # <router> <masquerade flags>
    ip netns exec "$1" nft "
      table ip nat { chain post { type nat hook postrouting priority 100; oifname wan masquerade $2; }; }
      table ip filter {
        chain forward { type filter hook forward priority 0; ct status dnat accept; iifname wan ct state new drop; }
        chain input { type filter hook input priority 0; iifname wan ct state new drop; }
      }"
  }
  case $name in
    relay) nat routerA fully-random; nat routerB fully-random ;;
    port)
      nat routerA ""; nat routerB ""
      ip netns exec routerA nft insert rule ip nat post oifname wan udp sport $port snat to 203.0.113.2:42000 ;;
    forward)
      nat routerA ""; nat routerB fully-random
      ip netns exec routerA nft "table ip nat { chain pre { type nat hook prerouting priority -100; iifname wan udp dport $port dnat to 192.168.10.2; }; }" ;;
    *) nat routerA ""; nat routerB "" ;;
  esac

  mkfifo /run/hold; exec 7<> /run/hold   # the lobby ends when its input does
  ip netns exec lobby python3 "$repo/tools/local-lobby.py" --data /run/lobby --rendezvous $game=203.0.113.2 --bind 203.0.113.1 \
    <&7 > /run/lobby.out 2>&1 &
  for ((i = 0; i < 100; i++)); do grep -qs '^ready' /run/lobby.out && break; sleep 0.1; done

  common=(--map=MP_2P_steinfjord --port=$port --ticks="$ticks" --wait=60 --rendezvous=203.0.113.1 --game-id=$game)
  [[ -n ${SADK_INSTALL:-} ]] && common+=(--install="$SADK_INSTALL")
  ip netns exec hostpc dotnet "$dll" host "${common[@]}" --slots=human,remote --host=0.0.0.0 > /run/host.out 2>&1 & host=$!
  for ((i = 0; i < 600; i++)); do grep -qs 'waiting for the human slots' /run/host.out && break; kill -0 $host 2> /dev/null || break; sleep 0.1; done
  # punch: first a joiner that knows only the listed address
  shut=""
  if [[ $name == punch ]]; then
    ip netns exec joinpc dotnet "$dll" join "${common[@]}" --host=203.0.113.2 --ladder=direct > /run/alone.out 2>&1 \
      && shut="a joiner without the rendezvous came in, so the NAT proves nothing"
  fi
  code=0
  ip netns exec joinpc dotnet "$dll" join "${common[@]}" --host=203.0.113.2 ${cut:+--cut-at=300:12} > /run/join.out 2>&1 || code=$?
  hostcode=0; wait $host || hostcode=$?
  { echo "== host (exit code $hostcode)"; cat /run/host.out; [[ -f /run/alone.out ]] && echo "== joiner without the rendezvous" && cat /run/alone.out; echo "== joiner (exit code $code)"; cat /run/join.out; echo "== lobby"; cat /run/lobby.out /run/lobby/lobby.log 2> /dev/null; } > "$out/$name.txt"

  way=$(sed -n 's/^\[join\] reached the host \([A-Za-z]*\).*/\1/p' /run/join.out)
  case $name in
    punch) want="Direct or Punched" ;;
    port) want="Punched" ;;
    relay) want="Relayed" ;;
    lan) want="Lan" ;;
    forward) want="Direct" ;;
  esac
  back=1
  [[ -z $cut ]] || grep -q '^\[join\] Reconnected' /run/join.out || back=""
  took=$(sed -n 's/^\[join\] \([0-9]* ticks in [0-9]* ms\).*/\1/p' /run/join.out)
  if [[ -n $way && " $want " == *" $way "* && -z $shut && -n $back && $code == 0 && $hostcode == 0 ]]; then
    echo "$name: passed: the joiner came in $way${cut:+, came back after its connection ended}, in sync after ${took:-the match}"
    exit 0
  fi
  echo "$name: FAILED: came in ${way:-by no way} (wanted $want), exit codes $hostcode (host) and $code (joiner); see $out/$name.txt"
  [[ -z $shut ]] || echo "$shut"
  grep -h 'error' /run/host.out /run/join.out | head -4 || true
  exit 1
fi

# ---- outside: the options, what is needed, the cases ----
configuration=Debug out="" ticks=1000 cut="" cases=()
while (($#)); do
  case $1 in
    -c) configuration=$2; shift ;;
    -o) out=$2; shift ;;
    --ticks) ticks=$2; shift ;;
    --cut) cut=1 ;;
    -h|--help) sed -n '2,/^set /{/^set /d;s/^# \{0,1\}//;p}' "$0"; exit 0 ;;
    punch|port|relay|lan|forward) cases+=("$1") ;;
    *) echo "nat-test.sh: unknown case or option $1" >&2; exit 2 ;;
  esac
  shift
done
((${#cases[@]})) || cases=(punch port relay lan forward)
skip() { echo "nat-test.sh: skipped: $1"; exit 77; }
spaces=(unshare --user --map-root-user --net --mount --pid --fork --kill-child --mount-proc)
[[ $(uname) == Linux ]] || skip "network namespaces are Linux's"
for tool in unshare ip nft python3 dotnet; do command -v $tool > /dev/null || skip "$tool is not installed"; done
"${spaces[@]}" true 2> /dev/null || skip "this kernel or its settings give no namespaces to a user without root (kernel.unprivileged_userns_clone, kernel.apparmor_restrict_unprivileged_userns)"
"${spaces[@]}" nft "table ip t { chain c { type nat hook postrouting priority 100; masquerade fully-random; }; }" 2> /dev/null || skip "nft cannot make a NAT here (the kernel's nf_tables and nft_masq modules)"
python3 "$repo/tools/local-lobby.py" --find --rendezvous 7=203.0.113.2 > /dev/null 2>&1 || skip "no lobby server: set SADK_LOBBY to the lobby folder of a sadk-resurrected checkout"
dll=$(find "$repo/src/Sadk.Headless/bin" -path "*$configuration*" -name Sadk.Headless.dll 2> /dev/null | head -1)
[[ -n $dll ]] || skip "no $configuration build of src/Sadk.Headless (tools/build.sh all)"
out=${out:-$(mktemp -d -t sadk-nat-XXXXXX)}
mkdir -p "$out"; out=$(cd "$out" && pwd)
echo "nat-test.sh: ${cases[*]}, into $out"
failed=0
for c in "${cases[@]}"; do "${spaces[@]}" "$0" --inside "$c" "$out" "$dll" "$ticks" "$cut" || failed=1; done
exit $failed
