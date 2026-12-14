"""Genuine Delta Chat as the JOINER of our app's SecureJoin QR (the "second scan"
direction). Runs against `CoreTests invite`.

    python dc_join.py <accountsDir> <addr> <password> <peerAddr> <handoffDir>

Reads <handoffDir>/invite_qr.txt (our app's QR), scans it, and reports whether the
genuine core ends up with our key, a verified contact and an encrypted chat - which is
exactly what the Android side showed as failing. All core SecureJoin log lines are
echoed so the reason for any rejection is visible.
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
            if ev.kind in (EventType.WARNING, EventType.ERROR) or (ev.kind == EventType.INFO and ("ecure" in msg or "erif" in msg or "ncrypt" in msg or "key" in msg.lower())):
                log("   core: " + msg[:280])
            return ev
        account.wait_for_event = logged_wait
        account.start_io()
        log("self " + str(account.get_config("configured_addr")) + " fpr " + (account.self_contact.get_snapshot().get("fingerprint") or "?"))

        qr_path = os.path.join(handoff, "invite_qr.txt")
        deadline = time.time() + 240
        while not os.path.exists(qr_path) and time.time() < deadline:
            time.sleep(1)
        if not os.path.exists(qr_path):
            log("no invite_qr.txt")
            return
        qr = open(qr_path).read().strip()
        log("scanning our app's QR: " + qr[:70] + "...")

        # Join as the scanner (Bob).
        chat = account.secure_join(qr)
        log("secure_join returned chat id %s" % chat.id)

        # Wait for the joiner handshake to finish (or fail).
        peer_contact = None
        deadline = time.time() + 300
        done = False
        while time.time() < deadline and not done:
            ev = account.wait_for_event()
            if ev.kind == EventType.SECUREJOIN_JOINER_PROGRESS:
                log("joiner progress: %s" % ev.progress)
                if ev.progress == 1000:
                    done = True
            elif ev.kind == EventType.CONTACTS_CHANGED and ev.get("contact_id"):
                peer_contact = ev.contact_id
        log("joiner done=%s" % done)

        # What does the genuine core now think of our app?
        time.sleep(3)
        snap = chat.get_full_snapshot()
        d = snap._snapshot if hasattr(snap, "_snapshot") else dict(snap.__dict__)
        keys = [k for k in d.keys() if any(w in k.lower() for w in ("protect","encrypt","verif","secure","key","send"))]
        log("chat snapshot (relevant): " + ", ".join("%s=%s" % (k, d.get(k)) for k in keys))
        # any info/system messages in the chat (the warning the user sees)
        try:
            for mid in chat.get_messages():
                ms = mid.get_snapshot()
                if ms.is_info or ms.system_message_type not in (None, "Unknown"):
                    log("  info-msg: sys=%s text=%r" % (ms.get("system_message_type"), (ms.text or "")[:90]))
        except Exception as e:
            log("  (msgs dump failed: %r)" % e)
        # The contact for our app.
        found = None
        for c in account.get_contacts():
            cs = c.get_snapshot()
            if (cs.address or "").lower() == peer.lower():
                found = cs
                break
        if found:
            log("peer contact: verified=%s is_key_contact=%s fpr=%s" % (
                found.get("is_verified"), found.get("is_key_contact"), found.get("fingerprint")))
        else:
            log("peer contact NOT FOUND for %s" % peer)

        # Send a message and see whether the core encrypts it to our app.
        try:
            m = chat.send_text("hello from real deltachat, invite direction")
            time.sleep(2)
            ms = m.get_snapshot()
            log("our outgoing msg: show_padlock=%s state=%s" % (ms.show_padlock, ms.state))
        except Exception as e:
            log("send failed: %r" % e)

        # Give our app time to reply.
        deadline = time.time() + 60
        while time.time() < deadline:
            ev = account.wait_for_event()
            if ev.kind == EventType.INCOMING_MSG and ev.get("msg_id"):
                try:
                    snap = account.get_message_by_id(ev.msg_id).get_snapshot()
                    log("incoming from app: text=%r padlock=%s" % (snap.text, snap.show_padlock))
                    break
                except Exception:
                    pass
        log("done")


if __name__ == "__main__":
    main()
