import json
import random
import string
import urllib.request

API = "https://api.mail.tm"


def req(method, path, data=None, token=None):
    headers = {"Accept": "application/json"}
    body = None
    if data is not None:
        headers["Content-Type"] = "application/json"
        body = json.dumps(data).encode("utf-8")
    if token:
        headers["Authorization"] = f"Bearer {token}"
    r = urllib.request.Request(API + path, data=body, headers=headers, method=method)
    with urllib.request.urlopen(r, timeout=30) as resp:
        raw = resp.read().decode("utf-8")
        return json.loads(raw) if raw else {}


domains = req("GET", "/domains")
print("domains_type", type(domains), list(domains)[:5] if isinstance(domains, dict) else domains)
member = domains["hydra:member"] if isinstance(domains, dict) else domains
domain = member[0]["domain"]
local = "gtmproof" + "".join(random.choices(string.digits, k=8))
address = f"{local}@{domain}"
password = "MailTmTemp1!"
acct = req("POST", "/accounts", {"address": address, "password": password})
tok = req("POST", "/token", {"address": address, "password": password})
out = {
    "address": address,
    "password": password,
    "accountId": acct.get("id"),
    "token": tok.get("token"),
}
print(json.dumps(out, indent=2))
open("deploy/signup-proof-2026-12-07/mailtm.json", "w", encoding="utf-8").write(
    json.dumps(out, indent=2) + "\n"
)
