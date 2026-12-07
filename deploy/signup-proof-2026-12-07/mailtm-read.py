import json
import re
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


msgs = get("/messages")
member = msgs.get("hydra:member") if isinstance(msgs, dict) else msgs
print("count", len(member) if isinstance(member, list) else member)
mid = member[0]["id"]
full = get(f"/messages/{mid}")
open("deploy/signup-proof-2026-12-07/mailtm-message.json", "w", encoding="utf-8").write(
    json.dumps(full, indent=2, default=str)[:8000]
)
parts = []
for k in ("subject", "intro", "text", "html"):
    v = full.get(k)
    if isinstance(v, list):
        parts.append("\n".join(str(x) for x in v))
    elif v:
        parts.append(str(v))
text = "\n".join(parts)
print("subject", full.get("subject"))
print("from", full.get("from"))
codes = re.findall(r"\b(\d{6})\b", text)
print("codes", codes)
if codes:
    open("deploy/signup-proof-2026-12-07/verify-code.txt", "w", encoding="utf-8").write(codes[0] + "\n")
    print("SAVED", codes[0])
else:
    print("TEXT_SNIP", text[:1500])
