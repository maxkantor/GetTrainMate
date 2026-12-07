import json
import re
import time
import urllib.request

cfg = json.load(open("deploy/signup-proof-2026-12-07/mailtm.json", encoding="utf-8"))
token = cfg["token"]
API = "https://api.mail.tm"


def get(path):
    r = urllib.request.Request(
        API + path,
        headers={"Accept": "application/json", "Authorization": f"Bearer {token}"},
    )
    with urllib.request.urlopen(r, timeout=30) as resp:
        return json.loads(resp.read().decode("utf-8"))


for i in range(12):
    msgs = get("/messages")
    member = msgs.get("hydra:member") if isinstance(msgs, dict) else msgs
    if not isinstance(member, list):
        member = []
    print(f"poll {i} count={len(member)}")
    if member:
        mid = member[0]["id"]
        full = get(f"/messages/{mid}")
        text = (full.get("text") or "") + "\n" + (full.get("html") or "") + "\n" + str(
            full.get("subject")
        )
        open("deploy/signup-proof-2026-12-07/mailtm-message.json", "w", encoding="utf-8").write(
            json.dumps(full, indent=2)[:5000]
        )
        codes = re.findall(r"\b(\d{6})\b", text)
        print("subject", full.get("subject"))
        print("codes", codes)
        if codes:
            open("deploy/signup-proof-2026-12-07/verify-code.txt", "w", encoding="utf-8").write(
                codes[0] + "\n"
            )
            break
    time.sleep(5)
else:
    print("NO_MESSAGE")
