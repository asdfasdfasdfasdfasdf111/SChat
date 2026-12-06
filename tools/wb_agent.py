#!/usr/bin/env python3
"""把 WorkBuddy 当成 DSH 的子 agent 用。

依赖：WorkBuddy 以 CDP 启动（open -a WorkBuddy --args --remote-debugging-port=9222）

用法：
  python3 tools/wb_agent.py ask  "指令"        # 发送 + 等完成 + 打印回复
  python3 tools/wb_agent.py send "指令"        # 只发送
  python3 tools/wb_agent.py wait [超时秒]      # 等当前回合完成 + 打印回复
  python3 tools/wb_agent.py head            # 只看状态
"""
import asyncio, sys, time
from playwright.async_api import async_playwright

CDP = "http://127.0.0.1:9222"
BUSY = ("等待模型响应", "正在处理", "正在执行", "思考中", "深度思考", "小齿轮努力转动中", "已消耗")

async def _page(pw):
    b = await pw.chromium.connect_over_cdp(CDP)
    return b, b.contexts[0].pages[0]

async def _state(p):
    t = await p.evaluate("document.body.innerText")
    busy = any(k in t for k in BUSY) and "已完成" not in t.split("已消耗")[-1][:40]
    return t, busy

async def send(msg):
    async with async_playwright() as pw:
        b, p = await _page(pw)
        box = p.get_by_placeholder("今天帮你做些什么？ @ 引用对话文件，/ 调用技能与指令")
        if await box.count() == 0:
            box = p.locator("[contenteditable='true']").last
        await box.click(); await p.wait_for_timeout(250)
        await p.keyboard.insert_text(msg); await p.wait_for_timeout(300)
        await p.keyboard.press("Enter"); await p.wait_for_timeout(1500)
        print("SENT")

async def wait(timeout=600):
    t0 = time.time()
    async with async_playwright() as pw:
        b, p = await _page(pw)
        await p.wait_for_timeout(1200)
        while time.time() - t0 < timeout:
            t, busy = await _state(p)
            if not busy:
                # 完成：打印最后一个助手回复（取尾部足够长再截）
                tail = t[-6000:]
                print("=== REPLY ===")
                print(tail)
                return
            await p.wait_for_timeout(3000)
        print("=== TIMEOUT，当前尾部 ==="); print((await _state(p))[0][-1500:])

async def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "head"
    arg = sys.argv[2] if len(sys.argv) > 2 else ""
    if cmd == "send": await send(arg)
    elif cmd == "ask":
        await send(arg); await wait(int(sys.argv[3]) if len(sys.argv) > 3 else 900)
    elif cmd == "wait": await wait(int(arg) if arg else 900)
    else:
        async with async_playwright() as pw:
            b, p = await _page(pw)
            t, busy = await _state(p)
            print("busy=", busy, "| 长度", len(t)); print(t[-500:])

asyncio.run(main())
