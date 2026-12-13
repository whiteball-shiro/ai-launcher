"""Offline simulator regression test, never the Windows executable.

Run: python Tests/preview_smoke.py
Requires Playwright + Chromium. Set HALO_CHROMIUM for an existing headless binary.
Optional: HALO_CAPTURES points to a fresh output directory for local PNG renders.
"""
import os
from pathlib import Path
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[1]
PAGE = (ROOT / "Preview" / "index.html").as_uri()
CAPTURES = Path(os.environ["HALO_CAPTURES"]) if os.getenv("HALO_CAPTURES") else None
checks = 0


def check(ok, reason):
    global checks
    if not ok:
        raise AssertionError(reason)
    checks += 1


def capture(page, key):
    if CAPTURES:
        CAPTURES.mkdir(exist_ok=True, parents=True)
        page.screenshot(path=str(CAPTURES / (key + ".png")), full_page=True)


def run(browser):
    ctx = browser.new_context(locale="zh-CN", viewport={"width": 1210, "height": 804},
                              device_scale_factor=float(os.getenv("HALO_SCALE", "1")))
    # A request is a failure, even if blocked. Never require network or clipboard access.
    remote = []
    errors = []
    ctx.route("http://**/*", lambda route: route.abort())
    ctx.route("https://**/*", lambda route: route.abort())
    page = ctx.new_page()
    page.set_default_timeout(5000)
    page.on("request", lambda r: remote.append(r.url) if r.url.startswith(("http:", "https:")) else None)
    page.on("pageerror", lambda err: errors.append(str(err)))
    page.on("console", lambda msg: errors.append(msg.text) if msg.type == "error" else None)
    page.goto(PAGE)
    page.wait_for_timeout(600)
    at = page.locator
    click = page.click
    read = page.text_content
    query = page.input_value
    tick = page.wait_for_timeout
    for w, h in [(1210,804), (1366,768), (1920,1080), (910,610), (890,650), (390,844), (320,640)]:
        page.set_viewport_size({"width":w,"height":h})
        tick(400)
        check(page.evaluate("document.body.scrollWidth<=innerWidth"), f"no page overflow at {w}")
        check(page.evaluate("document.querySelector('main').scrollWidth<=document.querySelector('main').clientWidth"), f"main fits {w}")
        check(at(".tile").count() == 8 and at(".tile .markArt svg").count() == 8, f"rendered cards at {w}")
        check(at("button:visible").evaluate_all(
            "els=>els.every(b=>b.getBoundingClientRect().left>=-1 && b.getBoundingClientRect().right<=innerWidth+1)"),
            f"all controls reachable at {w}")
        capture(page, f"preview-{w}")
    print("PASS: seven viewports from 320 × 640 to 1920 × 1080")
    check(at("#layoutMap").is_visible() and at("#query").is_visible(),"narrow layout and search available")
    click("#settingsButton")
    check(at("#settings").is_visible(), "settings open on small screen")
    check(at("#settings").evaluate("b=>b.scrollWidth<=b.clientWidth"), "narrow settings content fits")
    capture(page, "settings-320")
    page.keyboard.press("Escape")
    page.set_viewport_size({"width":1210,"height":804})
    tick(450)

    # Real wall-clock pointer interaction, including cancellation and dwell races.
    page.hover("#card-a2 .icon")
    # Leave a generous margin for cross-process browser dispatch on busy hosts.
    # Observe the complete dwell against the page's monotonic clock separately below.
    tick(1800)
    check("秒" in read("#card-a2 small") and "3 个" in read("#windowCount"), "before 3 seconds")
    page.hover("#card-a3 .icon")
    tick(1400)
    check("3 个" in read("#windowCount") and "秒" not in read("#card-a2 small"), "no transferred timer")
    page.keyboard.press("Escape")
    check("秒" not in read("#card-a3 small"), "Escape cancels")
    page.hover("#card-a5 .icon")
    tick(3110)
    check("3 个" in read("#windowCount") and "办公应用" in read("#card-a5 small"), "office never hover-opens")
    page.evaluate("""()=>{
        const icon=document.querySelector('#card-a2 .icon'), status=document.querySelector('#status');
        icon.addEventListener('mouseenter',()=>{
            const start=performance.now();
            const observer=new MutationObserver(()=>{
                if(status.textContent.includes('打开 Gemini')) {
                    window.dwellTime=performance.now()-start;
                    observer.disconnect();
                }
            });
            observer.observe(status,{childList:true});
        },{once:true,capture:true});
    }""")
    page.hover("#card-a2 .icon")
    tick(1200)
    capture(page, "dwell")
    at("#status").filter(has_text="打开 Gemini").wait_for(state="visible", timeout=6000)
    duration=page.evaluate("window.dwellTime")
    check(3000<=duration<6000, f"actual pointer dwell was {duration} ms")
    print(f"PASS: measured pointer dwell {duration:.1f} ms")
    check("4 个" in read("#windowCount") and "打开 Gemini" in read("#status"), "AI opens after 3s")
    tick(3040)
    check("打开 Gemini" in read("#status") and "4 个" in read("#windowCount"), "only once per dwell")
    page.hover("#card-a3 .icon")
    tick(320)
    click("#card-a3 .icon")
    check("打开 DeepSeek" in read("#status") and not at(".counting").count(), "click cancels pending hover")
    print("PASS: real-time icon dwell, switching, Escape, click and office exclusion")

    for label in ["均分", "主副", "分栏", "分行", "自定义"]:
        at("#layouts").get_by_text(label,exact=True).click()
        tick(370)
        check(at("#layouts [aria-pressed=true]").inner_text()==label, label+" selected")
        check(at("#layoutMap .slot").count()==5, "mapped open apps")
        check(at("#layoutMap").evaluate("""el=>Array.from(el.children).every(s=>s.offsetLeft>=0 &&
            s.offsetTop>=0 && s.offsetLeft+s.offsetWidth<=el.clientWidth+1 &&
            s.offsetTop+s.offsetHeight<=el.clientHeight+1)"""), label+" cells fit")
    at("#layouts").get_by_text("主副", exact=True).click()
    click("#remember")
    check("记忆位置" in read("#mapLabel"), "remember layout")
    click("#restore")
    check(not at("#auto").is_checked(), "restore pauses auto arrange")
    click("#auto")
    click("#settingsButton")
    capture(page, "settings")
    before = at("#hero").evaluate("el=>getComputedStyle(el).backgroundImage")
    page.fill("#colorA","bad")
    check(at("#apply").is_disabled() and "六位" in read("#validation"), "invalid color")
    at("#palette [aria-label=靛蓝]").click()
    at("#settings").get_by_text("取消",exact=True).click()
    check(at("#hero").evaluate("el=>getComputedStyle(el).backgroundImage")==before, "settings cancel")
    click("#settingsButton")
    at("#palette [aria-label=暮色]").click()
    page.fill("#angle","147")
    page.fill("#ratio","68")
    page.fill("#gap","20")
    page.fill("#cols","3")
    page.select_option("#mode","1")
    click("#motion")
    click("#hover")
    click("#apply")
    check("237deg" in at("#hero").evaluate("el=>getComputedStyle(el).backgroundImage"),"gradient angle")
    check(at("body").evaluate("el=>el.classList.contains('nomotion')"),"disable motion")
    page.hover("#card-a0 .icon")
    check(not at(".counting").count(), "hover disabled")
    click("#settingsButton")
    check(query("#gap")=="20" and query("#ratio")=="68" and query("#cols")=="3", "layout preferences retained")
    click("#gradient")
    check(at("#angle").is_disabled() and at("#colorB").is_disabled(), "solid ignores second stop")
    page.fill("#colorA","#FFFFFF")
    click("#apply")
    check(at("#hero").evaluate("el=>getComputedStyle(el).backgroundImage")=="none", "solid theme")
    check(at("#hero").evaluate("el=>parseFloat(getComputedStyle(el,'::before').backgroundColor.split(',')[3])>.56"), "white theme contrast veil")
    check(page.evaluate("""()=>{
      const temp=document.createElement('div');
      for(let r=0;r<=255;r+=51)for(let g=0;g<=255;g+=51)for(let b=0;b<=255;b+=51){
          const hex='#'+[r,g,b].map(c=>c.toString(16).padStart(2,'0')).join('');
          gradientStyle(temp,{...prefs,colorA:hex,gradient:false});
          const opacity=Number(temp.style.getPropertyValue('--veil').split(',')[3].split(')')[0]);
          const background=[r,g,b].map((v,i)=>Math.round(v*(1-opacity)+[6,23,31][i]*opacity));
          if(1.05/(.05+brightness(background))<4.5)return false;
      }
      return true;
    }"""), "white labels reach at least 4.5:1 across 216 sampled RGB backgrounds")
    print("PASS: five layouts, position memory, restore, 216 color samples, gradient, cancel, reduced motion")

    page.reload()
    tick(650)
    click("[data-filter=Desktop]")
    check(at(".tile").count()==4 and not at("#card-a0").count(), "office filter")
    page.keyboard.press("Control+f")
    check(at("#query").evaluate("el=>el===document.activeElement"),"search shortcut")
    page.fill("#query","excel")
    check(at(".tile").count()==1 and at("#card-a5").is_visible(), "case-insensitive search")
    page.fill("#query","missing")
    check(at(".empty").is_visible(),"empty result")
    click(".empty button")
    check(at(".tile").count()==8,"reset search and filter")
    click("#add")
    click("#saveApp")
    check("不能为空" in read("#appError"),"empty name")
    page.fill("#appName","ChatGPT")
    click("#saveApp")
    check("重复" in read("#appError"),"duplicate rejected")
    page.fill("#appName","会议记录")
    click("#saveApp")
    check("办公应用" in read("#card-a8 small") and at("#target option").count()==9,"add custom office entry")
    page.select_option("#target","a8")
    check(not at("#copyOpen").is_disabled() and at("#local").is_disabled() and "办公应用" in read("#relayHint"),
          "office relay supports explicit copy only")
    click("#swap")
    check(query("#source")=="a8" and query("#target")=="a0", "office can be a source")
    page.select_option("#source","a0")
    page.keyboard.press("Control+n")
    page.fill("#appName","自定义助手")
    page.select_option("#appKind","AI")
    click("#model")
    capture(page, "editor")
    click("#saveApp")
    check("本机模型" in read("#card-a9 small") and at("#target option").count()==10,"add local model")
    click("#card-a9 .more")
    at("#menu").get_by_text("设为接收方",exact=True).click()
    check(query("#target")=="a9","menu sets recipient")
    click("#card-a9 .more")
    at("#menu").get_by_text("移到首位 · 主窗口",exact=True).click()
    check(at(".tile").first.get_attribute("id")=="card-a9","reorder")
    click("#card-a0 .more")
    at("#menu").get_by_text("退出排列，不关应用",exact=True).click()
    check("2 个" in read("#windowCount"), "detach")
    click("#card-a0 .more")
    at("#menu").get_by_text("接入窗口",exact=True).click()
    check("3 个" in read("#windowCount"), "reconnect")
    click("#reset")
    check(at("#openGroup").is_disabled(), "empty group")
    click("#card-a9 .mark")
    click("#card-a5 .mark")
    click("#saveGroup")
    click("#reset")
    click("#loadGroup")
    check(at(".mark:checked").count()==2 and at("#card-a5 .mark").is_checked(), "group restored")
    click("#openGroup")
    check("Excel" in read("#confirmText") and "自定义助手" in read("#confirmText"), "group review lists apps")
    page.keyboard.press("Escape")
    check("3 个" in read("#windowCount"), "group cancel")
    click("#openGroup")
    click("#confirmOk")
    check("5 个" in read("#windowCount"), "group launch")
    print("PASS: application editor, validation, AI/office filters, shortcuts, group confirmation, reorder, detach")

    page.select_option("#source","a9")
    check(at("#copyOpen").is_disabled() and at("#local").is_disabled(), "no self-route")
    page.select_option("#source","a0")
    page.fill("#draft","文"*32001)
    check(len(query("#draft"))==32001 and at("#copyOpen").is_disabled() and at("#local").is_disabled(),
          "large pasted draft retained in full and blocked from sending")
    page.fill("#draft","交给评审的中文内容 🌏")
    click("[data-prompt]:nth-child(2)")
    original=query("#draft")
    check("请独立检查" in original and at("#local").is_enabled(),"prompt and explicit API selection")
    click("#local")
    page.keyboard.press("Escape")
    check(query("#draft")==original and at(".historyRow").count()==2, "model cancellation")
    click("#local")
    click("#confirmOk")
    check("模拟回复" in query("#draft") and query("#source")=="a9" and query("#target")=="a0", "local demo and route advance")
    check(at(".historyRow").count()==3, "history item")
    at(".historyRow").first.get_by_text("原文",exact=True).click()
    click("#confirmOk")
    check(query("#draft")==original and query("#target")=="a9", "recover original")
    click("#swap")
    check(query("#source")=="a9" and query("#target")=="a0", "swap source and destination")
    page.keyboard.press("Control+Enter")
    check("没有改动剪贴板" in read("#status") and at(".historyRow").count()==4, "copy demo without clipboard")
    at(".historyRow").first.get_by_text("接回复",exact=True).click()
    check(at("#receiveReply").is_disabled(),"empty manual reply blocked")
    page.fill("#manualReply","暂不接收")
    page.keyboard.press("Escape")
    check(query("#draft")==original, "cancel preserves original")
    at(".historyRow").first.get_by_text("接回复",exact=True).click()
    page.fill("#manualReply","手动带回的结果")
    click("#receiveReply")
    check(query("#draft")=="手动带回的结果" and query("#source")=="a0" and query("#target")=="a9", "manual reply advances source")
    check(at(".historyRow").first.get_by_text("原文",exact=True).is_visible(),"manual reply preserves original")
    click("#clearHistory")
    click("#confirmOk")
    check(at(".historyRow").count()==0 and query("#draft")=="手动带回的结果", "history erase preserves draft")
    click("#clearDraft")
    click("#confirmOk")
    check(query("#draft")=="" and at("#copyOpen").is_disabled(), "blank blocked")
    click("#card-a9 .more")
    at("#menu").get_by_text("从工作台移除",exact=True).click()
    click("#confirmOk")
    check(not at("#card-a9").count() and at("#target option").count()==9, "removal reconciles routes")
    page.reload()
    tick(550)
    check(at(".tile").count()==8 and at(".historyRow").count()==2, "refresh discards private session")
    check(not remote and not errors, f"no network or console errors: {remote} / {errors}")
    print("PASS: draft review, mock call, original/response, relay, erase, no external requests or console errors")
    print(f"PASS: {checks} independent offline preview assertions")
    ctx.close()


if __name__ == "__main__":
    with sync_playwright() as playwright:
        kwargs = {"headless":True}
        if os.getenv("HALO_CHROMIUM"):
            kwargs["executable_path"]=os.environ["HALO_CHROMIUM"]
        browser = playwright.chromium.launch(**kwargs)
        try:
            run(browser)
        finally:
            browser.close()
