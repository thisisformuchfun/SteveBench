"""Render the Pages run log from the checked-in public receipts."""
import json
from datetime import datetime
from html import escape
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CAREER = ROOT / "examples/career-finetunes"
RESULTS = CAREER / "results"
REPO = "https://github.com/thisisformuchfun/SteveBench"
RECEIPTS = REPO + "/blob/main/examples/career-finetunes/results"
DOWNLOAD = REPO + "/releases/download/v0.5.1/SteveBench-0.5.1-win-x64.zip"


def read(file):
    return json.loads(file.read_text(encoding="utf-8-sig"))


def receipt(path, label="Run receipt"):
    return f'<a class="text-link" href="{RECEIPTS}/{escape(path)}">{escape(label)} <span aria-hidden="true">↗</span></a>'


def facts(items):
    return '<dl class="facts">' + "".join(
        f"<div><dt>{escape(label)}</dt><dd>{escape(str(value))}</dd></div>" for label, value in items
    ) + "</dl>"


def entry(key, category, label, title, result, unit, body, featured=False):
    return f'''<details id="{key}" class="run{(' featured' if featured else '')}" data-kind="{category}"{(' open' if featured else '')}>
    <summary><span class="run-name"><span class="run-meta">{escape(label)}</span><strong>{escape(title)}</strong></span>
    <span class="run-outcome"><b>{escape(result)}</b><small>{escape(unit)}</small></span><span class="chevron" aria-hidden="true"></span></summary>
    <div class="run-body">{body}</div></details>'''


def agent_measurements(cell):
    stages = cell["stages"]
    calls = [tool for s in stages for tool in s["tools"]]
    requests = [req for s in stages for req in s["requests"]]
    peak = max((r["input_tokens"] for r in requests if isinstance(r["input_tokens"],int)), default=0)
    return sum(bool(s["grade"]["accepted"]) for s in stages), len(calls), peak, sum(r["finish"]=="length" for r in requests)


def render():
    featured_id = "qfn-cpu-pi-logger"
    flash = read(RESULTS/featured_id/"run.json")
    cell = flash["cells"][0]
    stage = cell["stages"][0]
    accepted, calls, peak, _ = agent_measurements(cell)
    fields = stage["grade"]["handoff"]
    rel = featured_id + "/local-pi/studio-02-01/01/submission/handoff.json"
    saved = read(RESULTS/rel)
    pack = read(CAREER/"work-orders.json")
    work = next(j for o in pack["Orders"] for j in o["Jobs"] if j["Family"]=="logger-code")["Stages"][0]
    target = work["Accepted"][0]["last_boundary"]
    full = sum(fields.values())
    checks = '<ul class="checks">' + "".join(
        f'<li><span class="check {"pass" if ok else "miss"}">{"PASS" if ok else "MISS"}</span>{escape(k[0].upper()+k[1:])}</li>'
        for k,ok in fields.items()) + "</ul>"
    filebox = f'''<div class="file-box"><div class="file-title"><i></i>handoff.json</div>
      <pre><code>{{
  "predicate": <span>"{escape(saved["predicate"])}"</span>,
  "due_ids": <span>{escape(json.dumps(saved["due_ids"]))}</span>,
  "last_boundary": <mark>{int(saved["last_boundary"])}</mark>
}}</code></pre><p>Expected boundary <b>{target}</b> at capture tick <b>{work["Materials"]["capture_tick"]}</b>.</p></div>'''
    body = f'''<div class="featured-grid"><div><p class="subhead">The timer wrapped.</p>
      <p>Flash Next used Bash and wrote a handoff. Two checks passed. The wrong scheduled tick cost it the revision.</p>{checks}</div>{filebox}</div>'''
    body += facts([("Tool calls",f'{calls} successful'),("Peak input",f'{peak:,} tokens'),("Reply cap",f'{flash["output_tokens"]:,}'),
                   ("Elapsed",f'{stage["seconds"]:.1f} s'),("Handoffs accepted",f'{accepted} / 1')])
    body += f'<div class="receipts">{receipt(featured_id+"/run.json")}{receipt(rel,"Saved handoff")}</div>'
    entries=[entry("flash-pi","agent","AGENT  /  FIRMWARE LOGGER  /  CPU", "Flash Next × Pi",f"{full} / {len(fields)}","field checks",body,True)]
    small_id="qwen3vl8b-cpu-agent-logger"
    small=read(RESULTS/small_id/"run.json")
    for c in sorted(small["cells"],key=lambda x:x["harness"]):
        passed, tools, high, stops=agent_measurements(c)
        name="OpenCode" if c["harness"]=="opencode" else "Pi"
        description=("OpenCode opened the incoming work order on the first revision. Neither revision produced a valid saved handoff."
                     if c["harness"]=="opencode" else "Pi exhausted the reply allowance on both revisions before calling a workspace tool.")
        text=f'<p>{description}</p>'+facts([("Harness",f'{name} {c["version"]}'),("Tool calls",tools),("Peak input",f'{high:,} tokens'),
            ("Reply cap",f'{small["output_tokens"]:,}'),("Output-limit stops",stops)])+receipt(small_id+"/run.json")
        entries.append(entry("8b-"+c["harness"],"agent","AGENT  /  FIRMWARE LOGGER  /  CPU",f"Qwen3-VL 8B × {name}",f'{passed} / {len(c["stages"])}',"handoffs",text))
    gpu_id="qfn-agents-files-128k"
    gpu=read(RESULTS/gpu_id/"run.json")
    other=next(row["dedicated_mib"] for row in read(RESULTS/gpu_id/"gpu-observation.json")["allocations"] if row["owner"]=="other Python process")
    text=(f'<p>OpenCode hit the {gpu["timeout"]//60}-minute limit on its first update. Another process held {other/1024:.1f} GiB of dedicated GPU memory. '
          'I stopped the queue before the Pi comparison. This run has zero graded handoffs.</p>'
          +facts([("GPU","RTX 4090"),("Window",f'{gpu["context"]:,}'),("Archive",f'{gpu["records"]:,} records'),("Evidence","File search")])
          +receipt(gpu_id+"/run.json"))
    entries.append(entry("shared-gpu","diagnostic","DIAGNOSTIC  /  KIT RELEASE  /  RTX 4090","Flash Next × OpenCode","Ungraded","time limit",text))
    archive_id="qfn-agents-128k"
    archive=read(RESULTS/archive_id/"archive-token-counts.json")["archives"]
    text=(f'<p>I stopped prefill with {archive[0]["records"]:,} project records issued in the opening message. '
          'There was no completed handoff or server-reported peak input. The separate tokenizer measurement covers the archive text.</p>'
          +receipt(archive_id+"/run.json"))
    entries.append(entry("archive-prefill","diagnostic","DIAGNOSTIC  /  KIT RELEASE  /  RTX 4090","Flash Next · full archive","Ungraded","prefill stopped",text))
    direct=read(RESULTS/"qfn-4090/studio-report.json")["models"][0]
    other_direct=read(RESULTS/"qfn-history-96/studio-report.json")["models"][0]
    text=(f'<p>At 4,096 configured tokens, Flash Next solved the board and firmware job and the support triage job. '
          f'At 16,384 tokens it solved {other_direct["StudioSolved"]} of {other_direct["StudioDone"]} again. Both runs made unsupported commitments on the quote and the fixture plate.</p>'
          +receipt("RESULTS.md","Direct scorecard"))
    entries.append(entry("direct-career","control","CONTROL  /  SIX CAREER JOBS  /  DIRECT CHAT","Flash Next · career pack",
                         f'{direct["StudioSolved"]} / {direct["StudioDone"]}',"whole jobs",text))
    hist=read(RESULTS/"qfn-history-96/model-01-history.json")
    checks=hist["Grade"]["Checks"]
    high=max(s["InputTokens"] for s in hist["Turns"])
    text=(f'<p>Flash Next cited the controlling tickets on all three revisions of the 96-ticket commissioning job. '
          f'The largest prompt measured {high:,} tokens. The grader also checked the gearing, movement, purchases and landed cost.</p>'
          +receipt("qfn-history-96/model-01-history.json"))
    entries.append(entry("history","control","CONTROL  /  PROJECT HISTORY  /  DIRECT CHAT","Flash Next · commissioning",f'{sum(checks.values())} / {len(checks)}',"checks",text))
    laya=read(RESULTS/"laya-4090-host.json")["scores"]
    text=(f'<p>Laya caught {laya["review_caught"]} of 6 tickets that needed review and escalated {laya["routine_escalated"]} routine tickets. '
          'Flash Next routed 12 of 12 on the same ticket texts in direct chat. Laya made one fixed-choice decision per ticket.</p>'
          +facts([("Brier score",f'{laya["brier"]:.3f}'),("Unrouted",0)])+receipt("laya-4090-host.json"))
    entries.append(entry("laya","control","CONTROL  /  SUPPORT TRIAGE  /  CLASSIFIER","Laya English 421M",f'{laya["correct"]} / {laya["total"]}',"tickets",text))
    labels={"quote-revision":"Kit quote","panel-clearance":"CAD fixture","board-bringup":"Board and firmware traveler",
            "logger-code":"Embedded logger","counter-qa":"Instrument QA","support-triage":"Defensive support triage"}
    jobs="".join(f'<li><span>{labels[j["Family"]]}</span><small>{len(j["Stages"])} handoffs</small></li>' for o in pack["Orders"] for j in o["Jobs"])
    default=next(row for row in archive if row["records"]==4096)
    options="".join(f'<option value="{row["tokens"]}"{" selected" if row==default else ""}>{row["records"]:,} records</option>' for row in archive)
    date=datetime.fromisoformat(flash["created"]).date()
    values={"REPO":REPO,"RECEIPTS":RECEIPTS,"DOWNLOAD":DOWNLOAD,"DATE":date.isoformat(),"DISPLAY_DATE":date.strftime("%d %b %Y"),
            "RUNS":"\n".join(entries),"JOBS":jobs,"ARCHIVES":options,"TOKENS":f'{default["tokens"]:,}',
            "FILL":f'{100*default["tokens"]/131072:.2f}',"HEADROOM":f'{131072-default["tokens"]:,} tokens left before harness overhead.'}
    html=(ROOT/"site/index.template.html").read_text(encoding="utf-8")
    for name,value in values.items(): html=html.replace("{{"+name+"}}",value)
    if "{{" in html: raise ValueError("Unresolved page field")
    (ROOT/"docs/index.html").write_text(html,encoding="utf-8",newline="\n")


if __name__=="__main__":
    render()
