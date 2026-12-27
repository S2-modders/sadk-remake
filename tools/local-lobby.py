#!/usr/bin/env python3
"""A lobby server of our own, for tests: the lobby of a sadk-resurrected checkout, copied into a folder of the test's and bound to one
address of this machine (never to every address, as the server binds itself).

  local-lobby.py --data FOLDER [--lobby CHECKOUT] [--bind 127.0.0.1] [--ports N] [--character ACCOUNT ...] [--no-relay]
      runs until its standard input closes or it is stopped; prints "ready" once it takes connections
  local-lobby.py --data FOLDER --rendezvous GAME=IP [--bind IP] [--no-relay]
      only the lobby's rendezvous and relay (UDP 7074 and the relay's ports), for a game whose owner sits at IP; everyone counts as
      logged in (tools/nat-test.sh, whose headless players have no lobby connection)
  local-lobby.py --data FOLDER --dump
      what the store in FOLDER holds: one line of JSON, account -> level, exp, gold, items of its first character
  local-lobby.py --find [--rendezvous GAME=IP]
      the lobby's folder this would use, or exit 3 when it cannot run here: no checkout, or this python3 lacks a package of the
      lobby's login (cryptography, twofish), which the rendezvous alone does not need

Nothing is written outside FOLDER: the package is copied there, and its accounts, mails, logs and captures land beside the copy.
--lobby: the folder with sadk_lobby/ in it; else $SADK_LOBBY, else sadk-resurrected/lobby beside this repository or one of the
folders above it. --ports N: the lobby's ports from N on (chat, world, bridge, relay, referee, rendezvous follow); without it the
server's own. --character ACCOUNT: an account that owns a character of the same name (a new character's purse and level).
--minutes N: the shortest match that is paid (the server's own: 2 minutes); the tests' matches are paid from 0 on.
"""
import argparse
import importlib.util
import json
import os
import shutil
import sys
import threading


def find_lobby(given):
    here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    places = [given, os.environ.get("SADK_LOBBY")]
    folder = here
    while os.path.dirname(folder) != folder:
        folder = os.path.dirname(folder)
        places.append(os.path.join(folder, "sadk-resurrected", "lobby"))
    for p in places:
        if p and os.path.isfile(os.path.join(p, "sadk_lobby", "server.py")):
            return os.path.abspath(p)
    return None


def missing_packages():
    """The packages of the lobby's login (its requirements.txt) this python3 does not have: without them the server ends at its start."""
    return [name for name in ("cryptography", "twofish") if importlib.util.find_spec(name) is None]


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--data")
    ap.add_argument("--lobby")
    ap.add_argument("--bind", default="127.0.0.1")
    ap.add_argument("--ports", type=int, default=0)
    ap.add_argument("--character", action="append", default=[])
    ap.add_argument("--minutes", type=float, default=None)
    ap.add_argument("--no-relay", action="store_true")
    ap.add_argument("--rendezvous", metavar="GAME=IP")
    ap.add_argument("--dump", action="store_true")
    ap.add_argument("--find", action="store_true")
    args = ap.parse_args()

    if args.find or not args.dump:
        lobby = find_lobby(args.lobby)
        if lobby is None:
            print("no lobby server: set SADK_LOBBY to the lobby folder of a sadk-resurrected checkout", file=sys.stderr)
            return 3
        missing = [] if args.rendezvous else missing_packages()
        if missing:
            print(f"the lobby's login needs {' and '.join(missing)}: {sys.executable} -m pip install {' '.join(missing)}", file=sys.stderr)
            return 3
        if args.find:
            print(lobby)
            return 0
    if not args.data:
        ap.error("--data is needed")
    if args.bind in ("", "0.0.0.0", "::"):
        ap.error("--bind takes one address of this machine")

    data = os.path.abspath(args.data)
    package = os.path.join(data, "sadk_lobby")
    if not args.dump:
        os.makedirs(data, exist_ok=True)
        shutil.copytree(os.path.join(lobby, "sadk_lobby"), package, dirs_exist_ok=True, ignore=shutil.ignore_patterns("__pycache__"))
    # before the first import: the package reads these once
    os.environ["SADK_STORE_PATH"] = os.path.join(data, "players.json")
    os.environ["SADK_MAIL_PATH"] = os.path.join(data, "mail.json")
    os.environ["SADK_ADVERTISE_IP"] = args.bind
    os.environ["SADK_RENDEZVOUS_BIND"] = args.bind
    if args.no_relay:
        os.environ["SADK_RELAY"] = "0"
    sys.dont_write_bytecode = True
    sys.path.insert(0, data)

    import socket

    class Bound(socket.socket):
        """A socket that takes the one address where the server asks for every one."""

        def bind(self, address):
            host, port = address[0], address[1]
            super().bind((args.bind if host in ("", "0.0.0.0") else host, port))

        def accept(self):
            # the server takes connections on the lobby's own port last, after every other listener stands
            if not Bound.ready and self.getsockname()[1] == config.LOBBY_PORT:
                Bound.ready = True
                print("ready", flush=True)
            return super().accept()

        ready = False

    socket.socket = Bound

    from sadk_lobby import config, log, store
    log.set_log_path(os.path.join(data, "lobby.log"))

    if args.dump:
        from sadk_lobby import savegame
        out = {}
        for account in store.all_players():
            for ch in account["characters"][:1]:
                sv = savegame.parse(ch["data"])
                out[account["username"]] = {"id": ch["char_id"], "level": sv.level, "exp": sv.exp, "gold": sv.gold,
                                            "items": [i[0] for i in sv.inventory if i], "fresh": sv.fresh}
        print(json.dumps(out))
        return 0

    if args.rendezvous:
        from sadk_lobby import rendezvous
        game, owner = args.rendezvous.split("=")
        rendezvous.owner_ip = {int(game): owner}.get
        rendezvous.logged_in = lambda ip: True
        rendezvous.start()
        print("ready", flush=True)
        while sys.stdin.buffer.read(1):
            pass
        rendezvous.stop()
        return 0

    if args.ports:
        names = ["LOBBY_PORT", "UC_PORT", "WORLD_PORT", "BRIDGE_PORT", "BRIDGE_RELAY_PORT", "REFEREE_PORT", "RENDEZVOUS_PORT"]
        for i, name in enumerate(names):
            setattr(config, name, args.ports + i)
        config.RELAY_PORT_FIRST = 0
    for name in args.character:
        if not store.list_characters(name):
            store.create_character(name, name, b"")

    from sadk_lobby import economy, rewards, server
    if args.minutes is not None:
        rewards.MIN_MINUTES = args.minutes
    # a new character's purse is written when it is first loaded (economy.load); here before the match, so a dump before and after compare
    for account in store.all_players():
        for ch in account["characters"][:1]:
            economy.load(ch["char_id"])

    def watch():
        # not over sys.stdin's buffer: a server that ends by itself would abort on its lock, which this thread holds
        while os.read(0, 1):
            pass
        os._exit(0)

    threading.Thread(target=watch, daemon=True).start()
    server.main(["--port", str(config.LOBBY_PORT), "--log", os.path.join(data, "lobby.log")])
    return 0


if __name__ == "__main__":
    sys.exit(main())
