"""Genuine Delta Chat doing a MUTUAL SecureJoin with our app (both scan each other),
against `CoreTests mutual`. Reports whether the genuine core ends up verified/encrypted
and echoes its SecureJoin log so the failing direction is visible.

    python dc_mutual.py <accountsDir> <addr> <password> <peerAddr> <handoffDir>
"""
import os
import sys
import time
from deltachat_rpc_client import DeltaChat, EventType, Rpc


def log(s):
    print(time.strftime("[%H:%M:%S] ") + s, flush=True)


def main():
    accounts_dir, addr, password, peer, handoff = sys.argv[1:6]
    server = os.environ.get("DELTACHAT_RPC_SERVER", "deltachat-rpc-server")
    with Rpc(accounts_dir=accounts_dir, rpc_server_path=server) as rpc:
        dc = DeltaChat(rpc)
        accounts = dc.get_all_accounts()
        account = accounts[0] if accounts else dc.add_account()
        if not account.is_configured():
            account.set_config("addr", addr)
            account.set_config("mail_pw", password)
            account.set_config("displayname", "Real DC")
            account.configure()
            log("configured")

        orig_wait = account.wait_for_event
        def logged_wait(event_type=None):
            ev = orig_wait(event_type)
            msg = str(ev.get("msg", ""))
            if ev.kind in (EventType.WARNING, EventType.ERROR) or (ev.kind == EventType.INFO and ("ecure-join" in msg or "ecurejoin" in msg or "erif" in msg or "Fingerprint" in msg)):
                log("   core: " + msg[:280])
            return ev
        account.wait_for_event = logged_wait
        account.start_io()
        log("self " + str(account.get_config("configured_addr")))

        # Publish our QR, then scan the peer's.
        with open(os.path.join(handoff, "join_qr.txt"), "w") as f:
            f.write(account.get_qr_code())
        log("published our QR")
        inv = os.path.join(handoff, "invite_qr.txt")
        deadline = time.time() + 180
        while not os.path.exists(inv) and time.time() < deadline:
            time.sleep(1)
        if not os.path.exists(inv):
            log("no invite_qr.txt")
            return
        time.sleep(1)
        peer_qr = open(inv).read().strip()
        chat = account.secure_join(peer_qr)
        log("scanned peer QR -> chat %s" % chat.id)

        inviter_ok = joiner_ok = False
        deadline = time.time() + 300
        while time.time() < deadline and not (inviter_ok and joiner_ok):
            ev = account.wait_for_event()
            if ev.kind == EventType.SECUREJOIN_INVITER_PROGRESS and ev.progress == 1000:
                inviter_ok = True
                log("inviter success (peer verified us)")
            elif ev.kind == EventType.SECUREJOIN_JOINER_PROGRESS:
                if ev.progress == 1000:
                    joiner_ok = True
                    log("joiner success (we verified peer)")

        time.sleep(3)
        snap = chat.get_full_snapshot()
        found = None
        for c in account.get_contacts():
            cs = c.get_snapshot()
            if (cs.address or "").lower() == peer.lower():
                found = cs
                break
        log("RESULT A1(genuine DC): inviterOk=%s joinerOk=%s | chat is_encrypted=%s is_protected=%s | peer verified=%s" % (
            inviter_ok, joiner_ok, snap.get("is_encrypted"), snap.get("is_protected"),
            found.get("is_verified") if found else "NO CONTACT"))
        try:
            m = chat.send_text("hello from real deltachat")
            time.sleep(2)
            log("our outgoing: padlock=%s" % m.get_snapshot().show_padlock)
        except Exception as e:
            log("send failed: %r" % e)
        log("done")


if __name__ == "__main__":
    main()
