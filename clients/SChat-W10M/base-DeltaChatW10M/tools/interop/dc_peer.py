"""The genuine Delta Chat side of the interop test (deltachat-rpc-client).

    python dc_peer.py <accountsDir> <addr> <password> <peerAddr> <handoffDir>

Runs in lockstep with `CoreTests online`: writes first, expects the reply and a read
receipt, offers a SecureJoin QR through <handoffDir>/qr.txt, then a group, a reaction
and a file.
"""
import os
import sys
import time
from deltachat_rpc_client import DeltaChat, EventType, Rpc


def log(s):
    print(time.strftime("[%H:%M:%S] ") + s, flush=True)


def wait_msg(account, predicate, seconds, what):
    log("waiting: " + what)
    deadline = time.time() + seconds
    while time.time() < deadline:
        ev = account.wait_for_event()
        if ev.kind in (EventType.INCOMING_MSG, EventType.MSGS_CHANGED, EventType.REACTIONS_CHANGED, EventType.MSG_READ) and ev.get("msg_id"):
            try:
                msg = account.get_message_by_id(ev.msg_id)
                snap = msg.get_snapshot()
            except Exception:
                continue
            if predicate(ev, msg, snap):
                log("ok: " + what)
                return msg, snap
    log("TIMEOUT: " + what)
    return None, None


def main():
    accounts_dir, addr, password, peer, handoff = sys.argv[1:6]
    # deltachat-rpc-server must be on PATH, or named in DELTACHAT_RPC_SERVER.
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
        # Every event passes through here; the core's own warnings are worth seeing.
        orig_wait = account.wait_for_event
        def logged_wait(event_type=None):
            ev = orig_wait(event_type)
            if ev.kind in (EventType.WARNING, EventType.ERROR) or (ev.kind == EventType.INFO and ("ecure" in ev.get("msg", "") or "Received message" in ev.get("msg", ""))):
                log("   core: " + str(ev.get("msg", ""))[:240])
            return ev
        account.wait_for_event = logged_wait
        account.start_io()
        log("self " + account.get_config("configured_addr") + " fpr " + (account.self_contact.get_snapshot().get("fingerprint") or "?"))

        # SecureJoin first: on chatmail nothing unencrypted goes out, so the invite code
        # is how two accounts meet. We are the inviter.
        qr = account.get_qr_code()
        with open(os.path.join(handoff, "qr.txt"), "w") as f:
            f.write(qr)
        log("wrote qr: " + qr[:60] + "...")
        # Delta Chat 2.x contacts are keyed by fingerprint; the progress event names it.
        while True:
            ev = account.wait_for_event()
            if ev.kind == EventType.SECUREJOIN_INVITER_PROGRESS and ev.progress == 1000:
                contact = account.get_contact_by_id(ev.contact_id)
                break
        log("securejoin inviter success; contact verified: %s" % contact.get_snapshot().is_verified)
        chat = contact.create_chat()

        # their first message
        msg, snap = wait_msg(account, lambda ev, m, s: ev.kind == EventType.INCOMING_MSG and "hello from w10m" in (s.text or ""), 240, "hello from w10m core")
        if msg is None:
            return 2
        log("hello: text=%r padlock=%s state=%s chat protected=%s" % (snap.text, snap.show_padlock, snap.state, chat.get_full_snapshot().get("is_protected")))
        first = chat.send_text("hello from real deltachat")
        log("sent reply id " + str(first.id))
        msg.mark_seen()

        # read receipt for our reply
        deadline = time.time() + 120
        while time.time() < deadline and first.get_read_receipt_count() == 0:
            account.wait_for_event()
        log("read receipts on our reply: %d" % first.get_read_receipt_count())

        # a group
        group = account.create_group("Interop Group")
        group.add_contact(contact)
        gm = group.send_text("group hello from real deltachat")
        log("group message sent")
        msg, snap = wait_msg(account, lambda ev, m, s: ev.kind == EventType.INCOMING_MSG and "group reply" in (s.text or ""), 240, "group reply from w10m")
        if snap is not None:
            log("group reply: text=%r padlock=%s chat=%s" % (snap.text, snap.show_padlock, snap.chat_id))
            msg.send_reaction("👍")
            log("reacted")

        # their reaction on our group message
        deadline = time.time() + 120
        while time.time() < deadline:
            ev = account.wait_for_event()
            if ev.kind == EventType.INCOMING_REACTION:
                log("incoming reaction: %r on msg %s" % (ev.reaction, ev.msg_id))
                break

        # a file
        path = os.path.join(handoff, "hello.txt")
        with open(path, "w") as f:
            f.write("a small file from real delta chat\n")
        chat.send_file(path)
        log("file sent")
        time.sleep(20)
        account.stop_io()
        log("done")
        return 0


if __name__ == "__main__":
    sys.exit(main())
