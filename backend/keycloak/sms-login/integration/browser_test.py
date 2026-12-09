"""Real Chromium -> real Keycloak -> real PostgreSQL -> isolated HTTPS SMS fixture."""
import base64
import hashlib
import json
import os
import pathlib
import secrets
import ssl
import subprocess
import sys
import time
import urllib.parse
import urllib.request
from playwright.sync_api import sync_playwright

ROOT = "http://127.0.0.1:18081"
AUTH = ROOT + "/identity/realms/moon/protocol/openid-connect"
CALLBACK = ROOT + "/callback"
MOCK = "https://127.0.0.1:18443"
fixture = pathlib.Path(sys.argv[1])
tls = ssl.create_default_context(cafile=str(fixture / "sms.crt"))
realm = json.loads((fixture / "moon-realm.json").read_text())

def req(url, data=None, context=None):
    with urllib.request.urlopen(url, data=data, context=context, timeout=15) as response:
        return json.load(response)

def messages():
    return req(MOCK + "/__test/messages", context=tls)

def sql(statement):
    subprocess.run(["docker", "exec", "moon-ci-pg", "psql", "-U", "moonci", "-d", "otp",
                    "-v", "ON_ERROR_STOP=1", "-c", statement], check=True, stdout=subprocess.DEVNULL)

def reset(mode="ok"):
    # Isolate each scenario from the shared production rate policy; no production DB.
    sql("TRUNCATE moon_login_otp_challenge, moon_login_otp_send;")
    req(MOCK + "/__test/reset", json.dumps({"mode": mode}).encode(), tls)

def b64(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()

def persian_digits(value):
    return value.translate(str.maketrans("0123456789٠١٢٣٤٥٦٧٨٩", "۰۱۲۳۴۵۶۷۸۹۰۱۲۳۴۵۶۷۸۹"))


def begin(browser, mobile, headers=None):
    ctx = browser.new_context(extra_http_headers=headers or {})
    page = ctx.new_page()
    page.route(CALLBACK + "**", lambda route: route.fulfill(status=200, body="CI callback"))
    verifier = secrets.token_urlsafe(64)
    state = secrets.token_urlsafe(24)
    nonce = secrets.token_urlsafe(24)
    params = dict(client_id="moon-web", redirect_uri=CALLBACK, response_type="code",
                  scope="openid profile", state=state, nonce=nonce, prompt="login",
                  code_challenge=b64(hashlib.sha256(verifier.encode()).digest()),
                  code_challenge_method="S256", login_hint=mobile)
    page.goto(AUTH + "/auth?" + urllib.parse.urlencode(params))
    if not headers and mobile == realm["users"][0]["username"]:
        check_branded_login(page, False)
    field = page.locator("#moon-mobile")
    assert field.input_value() == persian_digits(mobile)
    field.fill(mobile)
    assert field.input_value() == persian_digits(mobile)
    page.locator("button[value=send]").click()
    page.locator("#moon-code").wait_for()
    if not headers and mobile == realm["users"][0]["username"]:
        check_branded_login(page, True)
        assert page.locator(".moon-muted bdi").inner_text() == persian_digits(mobile[:4] + "•••" + mobile[7:])
    assert not page.url.startswith(CALLBACK)
    return ctx, page, verifier, state, nonce

def check_branded_login(page, otp_step):
    assert page.locator("html").get_attribute("lang") == "fa"
    assert page.locator("html").get_attribute("dir") == "rtl"
    assert page.locator(".moon-card").is_visible()
    # A computed font-family alone would pass even when all font files failed.
    assert page.evaluate("""async () => {
      const faces = await document.fonts.load('400 16px Vazirmatn', 'سامانه ماه');
      const bold = await document.fonts.load('700 24px Vazirmatn', 'کد تأیید');
      return faces.length > 0 && bold.length > 0 &&
        [...faces, ...bold].every(face => face.status === 'loaded');
    }"""), "local Persian font did not load"

    assert page.locator(".moon-logo").evaluate("(img) => img.complete && img.naturalWidth > 0")
    assert page.locator(".moon-card").evaluate("(el) => getComputedStyle(el).borderRadius") == "20px"
    assert page.locator(".moon-primary").evaluate("(el) => getComputedStyle(el).backgroundImage").startswith("linear-gradient")
    field = page.locator("#moon-code" if otp_step else "#moon-mobile")
    assert field.is_visible()
    assert field.evaluate("(el) => getComputedStyle(el).textAlign") == ("center" if otp_step else "left")
    label = page.locator("label[for=moon-code]" if otp_step else "label[for=moon-mobile]")
    assert label.evaluate("(el) => getComputedStyle(el).textAlign") == "right"
    assert label.evaluate("(el) => getComputedStyle(el).direction") == "rtl"
    assert label.is_visible()
    assert field.evaluate("(el) => getComputedStyle(el).direction") == "ltr"
    assert field.get_attribute("maxlength") == ("6" if otp_step else "11")
    if otp_step:
        assert field.get_attribute("autocomplete") == "one-time-code"
        assert page.locator("button[value=resend]").is_visible()
        assert page.locator("button[value=edit]").is_visible()
    for width, height in ((320, 700), (360, 800), (390, 844), (430, 900), (768, 900), (1024, 900), (1440, 900)):
        page.set_viewport_size({"width": width, "height": height})
        assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), f"document overflow {width}"
        for control in page.locator(".moon-card input:visible, .moon-card button:visible, .moon-header a:visible, .moon-card a:visible").all():
            box = control.bounding_box()
            assert box and box["width"] > 0 and box["x"] >= -1 and box["x"] + box["width"] <= width + 1, f"login control bounds {width}"
        box = field.bounding_box()
        assert box and box["height"] >= 44
        assert page.locator(".moon-primary").bounding_box()["height"] >= 44
        if width <= 768:
            assert field.evaluate("(el) => parseFloat(getComputedStyle(el).fontSize)") >= 16
        # Observe secondary targets without concealing known legacy size gaps.
        # The web-only release must not silently replace the deployed identity theme.
        targets = page.locator(".moon-link:visible, .moon-back:visible").evaluate_all("(els) => els.map(el => ({width: Math.round(el.getBoundingClientRect().width), height: Math.round(el.getBoundingClientRect().height)}))")
        print(json.dumps({"responsiveIdentity": "otp" if otp_step else "mobile", "width": width, "secondaryTargetSizes": targets}), flush=True)
    page.set_viewport_size({"width": 1280, "height": 800})

def await_condition(predicate, label):
    deadline = time.monotonic() + 20
    while time.monotonic() < deadline:
        if predicate():
            return
        time.sleep(0.05)
    raise AssertionError(label)

def states():
    return subprocess.check_output(["docker","exec","moon-ci-pg","psql","-U","moonci",
        "-d","otp","-Atc","SELECT state FROM moon_login_otp_challenge ORDER BY challenge_id"]).decode().splitlines()

def await_delivery(count):
    await_condition(lambda: len(messages()) == count and "PENDING_DELIVERY" not in states(),
                    "delivery did not settle")

def otp(settled=True):
    if settled:
        await_delivery(1)
    else:
        await_condition(lambda: len(messages()) == 1, "transport not entered")
    rows = messages()
    assert len(rows) == 1, "expected one accepted transport request"
    code = rows[0]["parameters"][0]["value"]
    assert len(code) == 6 and code.isascii() and code.isdigit()
    return code

def submit(page, code):
    field = page.locator("#moon-code")
    field.fill(code)
    assert field.input_value() == persian_digits(code)
    page.locator("button[value=verify]").click()

def reject(page, code):
    submit(page, code)
    page.locator("#moon-code").wait_for()
    assert not page.url.startswith(CALLBACK)
    assert page.locator('[role="alert"]').count() > 0

def payload(token):
    part = token.split(".")[1]
    return json.loads(base64.urlsafe_b64decode(part + "=" * (-len(part) % 4)))

def accept(page, verifier, state, nonce, code, user):
    submit(page, code)
    if user.get("newInternalAccount"):
        # A fresh realm may require the user to complete their profile after
        # OTP. Exercise that browser step without disabling the realm check.
        page.wait_for_function("""() => location.pathname === '/callback' ||
            !!document.querySelector('input[name="firstName"]') ||
            !!document.querySelector('[role="alert"]')""")
        first_name = page.locator('input[name="firstName"]')
        if first_name.is_visible():
            first_name.fill("CI")
            page.locator('input[name="lastName"]').fill("Internal")
            page.locator('input[name="email"]').fill(user["username"] + "@example.invalid")
            first_name.locator("xpath=ancestor::form").locator('[type="submit"]').first.click()
        elif not page.url.startswith(CALLBACK):
            raise AssertionError("New internal account did not pass OTP or reach the profile step")
    page.wait_for_url(CALLBACK + "**")
    query = urllib.parse.parse_qs(urllib.parse.urlsplit(page.url).query)
    assert query.get("state") == [state] and "error" not in query
    tokens = req(AUTH + "/token", urllib.parse.urlencode(dict(
        grant_type="authorization_code", client_id="moon-web", code=query["code"][0],
        redirect_uri=CALLBACK, code_verifier=verifier)).encode())
    claims = payload(tokens["access_token"])
    assert claims["sub"] == user["id"]
    actual = set(claims.get("roles", []))
    expected = set(user["realmRoles"])
    domain_roles = {r["name"] for r in realm["roles"]["realm"]} | {"auditor"}
    assert actual & domain_roles == expected, "role isolation"
    assert payload(tokens["id_token"])["nonce"] == nonce
    assert claims["iss"] == ROOT + "/identity/realms/moon"
    audience = claims["aud"] if isinstance(claims["aud"], list) else [claims["aud"]]
    assert "moon-api" in audience
    assert claims.get("azp") == "moon-web"
    # Keycloak 26.6+ uses opaque random strings rather than UUID session IDs.
    # Compare signed sid to the actual token response without logging either.
    session_id = claims.get("sid")
    assert isinstance(session_id, str) and session_id and not any(c.isspace() for c in session_id)
    assert session_id == tokens["session_state"]
    proof = claims["moon_sms_proof"].split(":")
    assert len(proof) == 4 and proof[0] == "v1"
    assert 0 <= int(time.time()*1000) - int(proof[1]) < 120000
    assert len(proof[2]) == 36
    assert proof[3] == hashlib.sha256((user["id"]+"\n"+user["username"]).encode()).hexdigest()
    assert "moon_sms_proof" not in payload(tokens["id_token"])
    # Refresh may carry the original proof but must never manufacture a new OTP.
    refreshed = req(AUTH + "/token", urllib.parse.urlencode(dict(
        grant_type="refresh_token", client_id="moon-web",
        refresh_token=tokens["refresh_token"])).encode())
    assert payload(refreshed["access_token"])["moon_sms_proof"] == claims["moon_sms_proof"]
    assert payload(refreshed["access_token"])["sid"] == session_id
    return refreshed["access_token"]

with sync_playwright() as p:
    browser = p.chromium.launch()
    for user in (u for u in realm["users"] if u["enabled"] and not u.get("requiredActions")):
        reset()
        ctx,page,verifier,state,nonce = begin(browser,user["username"])
        code = otp()
        assert messages()[0]["mobile"] == user["username"]
        page.locator("button[value=resend]").click()
        page.locator("#moon-code").wait_for()
        assert len(messages()) == 1, "resend cooldown"
        wrong = "000000" if code != "000000" else "000001"
        reject(page,wrong)
        accept(page,verifier,state,nonce,code,user)
        # Durable consumption checked independently of redirect.
        result = subprocess.check_output(["docker","exec","moon-ci-pg","psql","-U","moonci",
            "-d","otp","-Atc","SELECT state FROM moon_login_otp_challenge"]).decode().strip()
        assert result == "CONSUMED"
        ctx.close()
    mobile = realm["users"][0]["username"]
    reset()
    ctx,page,verifier,state,nonce = begin(browser,mobile)
    code = otp()
    # Arabic-Indic keyboard and Persian clipboard are both localized and
    # the real server must still issue the correct OIDC subject.
    arabic_code = code.translate(str.maketrans("0123456789", "٠١٢٣٤٥٦٧٨٩"))
    accept(page,verifier,state,nonce,arabic_code,realm["users"][0])
    ctx.close()
    reset()
    ctx,page,*_ = begin(browser,mobile)
    code = otp()
    sql("UPDATE moon_login_otp_challenge SET expires_at=clock_timestamp()-interval '1 second';")
    reject(page,code)
    ctx.close()
    reset()
    ctx,page,*_ = begin(browser,mobile)
    code = otp()
    wrong = "000000" if code != "000000" else "000001"
    for _ in range(5):
        reject(page,wrong)
    reject(page,code)
    ctx.close()
    for invalid in ("09120000999","09120000997"):
        reset()
        ctx,page,*_ = begin(browser,invalid)
        await_condition(lambda: states() == ["INVALIDATED"], "unresolved challenge did not settle")
        assert messages() == [], "disabled or unknown account dispatched an SMS"
        reject(page,"123456")
        ctx.close()
    reset("hold")
    ctx,page,verifier,state,nonce = begin(browser,mobile)
    # Reaching the OTP form before the provider is released proves the
    # browser request does not wait for the SMS transport response.
    code = otp(settled=False)
    assert states() == ["PENDING_DELIVERY"]
    reject(page,code)
    assert states() == ["PENDING_DELIVERY"]
    req(MOCK + "/__test/release", b"{}", tls)
    await_delivery(1)
    accept(page,verifier,state,nonce,code,realm["users"][0])
    ctx.close()
    reset("reject")
    ctx,page,*_ = begin(browser,mobile)
    reject(page,otp())
    ctx.close()
    reset()
    ctx,page,*_ = begin(browser,mobile)
    code = otp()
    other_ctx,other_page,*_ = begin(browser,mobile)
    assert len(messages()) == 1
    reject(other_page,code)
    ctx.close()
    other_ctx.close()
    reset()
    ctx,page,*_ = begin(browser,"09120000998")
    submit(page,otp())
    page.locator("input[name=password-new]").wait_for()
    assert not page.url.startswith(CALLBACK), "required action bypass"
    ctx.close()
    # Each account is different, but the real TCP source is the same.
    # An attacker must not be able to bypass the five-per-source limit
    # by supplying a different forwarded address on each request.
    reset()
    for i,user in enumerate(realm["users"][:7]):
        headers = {"X-Forwarded-For": f"192.0.2.{i+1}", "X-Real-IP": f"198.51.100.{i+1}"}
        ctx,page,*_ = begin(browser,user["username"],headers)
        ctx.close()
        await_delivery(min(i+1,5))
        assert len(messages()) == min(i+1,5), "forged source bypassed shared limit"
    sources = subprocess.check_output(["docker","exec","moon-ci-pg","psql","-U","moonci",
        "-d","otp","-Atc","SELECT count(*) || ':' || count(DISTINCT source_key) FROM moon_login_otp_send"]).decode().strip()
    assert sources == "5:1", "unexpected source budget fragmentation"
    if os.environ.get("MOON_CI_INTERNAL_USER_API") == "1":
        from internal_user_rehearsal import run as internal_user_rehearsal

        def login(test_browser, user):
            reset()
            context, page, verifier, state, nonce = begin(test_browser, user["username"])
            try:
                return accept(page, verifier, state, nonce, otp(), user)
            finally:
                context.close()

        internal_user_rehearsal(browser, login, {
            role: user for user in realm["users"] if user["enabled"] and not user.get("requiredActions")
            for role in user["realmRoles"]
        })
    browser.close()
print("Real Caddy/Keycloak/Chromium/PostgreSQL OTP scenarios passed; SMS delivery is simulated.")
