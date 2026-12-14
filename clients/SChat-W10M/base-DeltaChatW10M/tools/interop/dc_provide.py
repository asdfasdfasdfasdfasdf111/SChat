"""The other device of an "Add second device" test: genuine Delta Chat offering its backup.

    python dc_provide.py <accountsDir> <qrOutFile>

Writes the DCBACKUP code to <qrOutFile>, then waits until a receiver has fetched the
backup (or fails), and prints what happened. Needs deltachat-rpc-server on PATH or in
DELTACHAT_RPC_SERVER.
"""
import os
import sys
import time
from deltachat_rpc_client import DeltaChat, Rpc


def log(s):
    print(time.strftime("[%H:%M:%S] ") + s, flush=True)


accounts_dir, qr_out = sys.argv[1:3]
server = os.environ.get("DELTACHAT_RPC_SERVER", "deltachat-rpc-server")
with Rpc(accounts_dir=accounts_dir, rpc_server_path=server) as rpc:
    dc = DeltaChat(rpc)
    account = dc.get_all_accounts()[0]
    log("providing backup of " + str(account.get_config("configured_addr")))
    future = rpc.provide_backup.future(account.id)
    qr = rpc.get_backup_qr(account.id)
    with open(qr_out, "w", encoding="utf-8") as f:
        f.write(qr)
    log("QR: " + qr)
    try:
        future()
        log("provider finished: backup delivered")
    except Exception as e:
        log("provider failed: " + repr(e))
