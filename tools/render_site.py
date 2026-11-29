"""Generate the README, leaderboard and per-design drilldowns from the same verified receipts."""
from html import escape
import json
import math
from pathlib import Path
import re

from rd_results import BENCH, MODELS, verified
from run import CASES, PROTOCOL, fingerprint

ROOT=BENCH.parent
SITE="https://thisisformuchfun.github.io/SteveBench/"
REPO="https://github.com/thisisformuchfun/SteveBench"
BLOB=REPO+"/blob/main/"
FROZEN=REPO+"/blob/v0.6.0/"
DOWNLOAD=REPO+"/releases/download/v0.6.0/SteveBench-0.6.0-win-x64.zip"
VOICE="I run R&D. I want to hand a local model a ridiculous prototype idea once and get back something I can build."
DETAIL={
    "deck":("Deck","Fit three packages around a raised keep-out while the beam, cables and center of mass all stay in spec."),
    "frontend":("Receiver","Choose real resistor and capacitor values for two gain ranges at their worst tolerance corners."),
    "capture":("Capture","Compile C99 and exercise a 16-bit timer through more than 4.29 billion elapsed ticks."),
    "lockin":("Lock-in","Recover in-phase and quadrature amplitudes through drift, missing phases and noisy samples."),
    "telemetry":("Codec","Match wire bytes exactly, then reject corrupt and noncanonical sensor frames."),
    "recorder":("Recorder","Schedule camera exposures across storage stalls without overflowing RAM before the drain.")}
PROBES={
    "deck":["3 mm plate margin and package-to-package separation.","3 mm clearance to the raised 12 × 12 mm screw boss.","Horizontal, unobstructed beam with a 38–47 mm edge gap.","Both center-to-center cable runs fit their lengths.","Three component masses place the center inside the allowed window."],
    "frontend":["Both networks use stocked component values.","Dim channel meets headroom and ADC resolution at resistor extremes.","Bright channel meets both gain limits at resistor extremes.","Both networks settle within their deadlines at maximum R and C.","Both reject short spikes at minimum R and C, including fixture capacitance."],
    "capture":["Standalone C99 compilation in a clean workspace.","Empty input, first event, hysteresis and both threshold values.","31- and 32-tick boundaries and rearming after a rejected candidate.","Crossing 65535 with and without an intervening rearm.","80,000 irregular samples and a cumulative clock beyond 32 bits."],
    "lockin":["Complete and incomplete cycles with a clean reference signal.","Linear background plus a noisy, incomplete cycle.","Missing conversions at nonuniform positions keep their original phases.","Very small signals and negative quadrature at large offsets.","Empty, sparse and rank-deficient series return null."],
    "telemetry":["Five exact encodings, including endpoints and a 32-sample frame.","Positive and negative deltas at 63/64 change the wire format.","Four independent decoding vectors including uppercase hex.","Flipped CRC bits on short and escaped frames.","Invalid escapes, trailing bytes, out-of-range values, damaged hex and bad counts."],
    "recorder":["A valid schedule and a zero-frame request.","Multi-slot exposures with adjacent starts and horizon boundaries.","Capacity checked on the write before any drain in that slot.","Two multi-frame plans with lumpy drain bandwidth and delayed writes.","Three impossible requests involving capacity, drainage and exposure overlap."]}


def link(url,label,cls=""):
    return f'<a href="{escape(url,quote=True)}"'+(f' class="{cls}"' if cls else "")+f'>{escape(label)}</a>'


def percent(n):
    return f"{100*n/len(CASES):.1f}".removesuffix(".0")+"%"


def stamp(run):
    return run["ended"][:10]+" UTC"


def badge(ok,text=None):
    return f'<span class="outcome {"pass" if ok else "fail"}">{escape(text or ("Pass" if ok else "Fail"))}</span>'


def write_page(rel,title,description,content):
    output=ROOT/"docs"/rel
    output.parent.mkdir(parents=True,exist_ok=True)
    template=(ROOT/"site/index.template.html").read_text(encoding="utf-8")
    for token,value in {"ROOT":"../"*(len(Path(rel).parts)-1),"TITLE":escape(title),"DESCRIPTION":escape(description,quote=True),
                        "CANONICAL":SITE+(rel if rel!="index.html" else ""),"CONTENT":content}.items():
        template=template.replace("{{"+token+"}}",value)
    output.write_text(template,encoding="utf-8",newline="\n")


def board_rows():
    rows=[]
    for model in MODELS:
        for harness in ("pi","opencode"):
            key=f"{model['id']}-{harness}"
            folder=BENCH/"results"/key
            if not folder.is_dir(): continue
            receipt=verified(folder,model)
            if receipt["harness"]!=harness: raise ValueError("Harness label does not match receipt")
            rows.append((model,key,receipt,sum(c["status"]=="resolved" for c in receipt["cases"])))
    return sorted(rows,key=lambda row:(row[2]["harness"]!="pi",-row[3],row[0]["name"].lower()))


def rank(rows,solved):
    return 1+sum(row[3]>solved for row in rows)


def readme(rows):
    lines=["# SteveBench","",VOICE,"","## RTX 4090 leaderboard","",
           "Every model gets the same six briefs and eight minutes per design. **% resolved** counts designs that pass all five checks.",""]
    for harness in ("pi","opencode"):
        group=[r for r in rows if r[2]["harness"]==harness]
        if not group: continue
        lines+=["| Model ("+("Pi" if harness=="pi" else "OpenCode")+") | % resolved | Designs passed | Quant · GPU layers |",
                "| --- | ---: | :--- | --- |"]
        for model,key,receipt,n in group:
            url=SITE+"runs/"+key+".html"
            bar="■"*n+"□"*(len(CASES)-n)
            layers="/".join(map(str,receipt["inference"].get("gpu_layers",[]))) or "Measured VRAM"
            lines.append(f"| [{model['name']}]({url}) | **[{percent(n)}]({url}#cases)** | `{bar}` {n}/{len(CASES)} | {model['quant']} · {layers} |")
        lines.append("")
    if rows:
        latest=max(stamp(row[2]) for row in rows)
        attempts=[case for row in rows for case in row[2]["cases"]]
        timeouts=sum(case["stop"]=="time limit" for case in attempts)
        lines+=[f"Latest run {latest}. On my everyday 4090 desktop, {timeouts} of {len(attempts)} attempts hit eight minutes.",""]
    else:
        lines+=["The first full-set runs are in progress.",""]
    lines+=["[Case-by-case results]("+SITE+"#matrix) · [Run it](distribution/RUNNING.md) · [Scoring and limits](benchmark/README.md)","",
            "## What they have to build","","| Design | What I test |","| --- | --- |"]
    for case in CASES:
        key=case["id"]
        lines.append(f"| [{case['title']}]({SITE}designs/{key}.html) | {DETAIL[key][1]} |")
    lines+=["","[Executable grader](benchmark/judge.py) · [Reference designs](benchmark/reference/) · [Windows download]("+DOWNLOAD+")",""]
    (ROOT/"README.md").write_text("\n".join(lines),encoding="utf-8",newline="\n")


def inline(text):
    text=escape(text)
    text=re.sub(r"`([^`]+)`",r"<code>\1</code>",text)
    return re.sub(r"\*\*(.+?)\*\*",r"<strong>\1</strong>",text)


def brief_html(source):
    # The frozen briefs use paragraphs, bullets, pipe tables and indented formulas.
    blocks=source.strip().split("\n\n")[1:]
    html=[]
    for block in blocks:
        lines=block.splitlines()
        if block.startswith("|"):
            fields=lambda row:[inline(s.strip()) for s in row.strip("|").split("|")]
            header="".join(f"<th>{v}</th>" for v in fields(lines[0]))
            body="".join("<tr>"+"".join(f"<td>{v}</td>" for v in fields(row))+"</tr>" for row in lines[2:])
            html.append("<table><thead><tr>"+header+"</tr></thead><tbody>"+body+"</tbody></table>")
        elif block.startswith("- "):
            html.append("<ul>"+"".join("<li>"+inline(s[2:])+"</li>" for s in lines)+"</ul>")
        elif block.startswith("    "): html.append("<pre>"+escape(block.strip())+"</pre>")
        else: html.append("<p>"+inline(block)+"</p>")
    return "".join(html)


def deck_drawing(data):
    parts=[("source",16,14,"#f4aa78",32),("detector",18,16,"#83bad2",20),("controller",26,16,"#a2c9ab",44)]
    try:
        points=[data[k] for k,*_ in parts]
        if any(len(p)!=2 or any(type(v) is not int or not -100<=v<=200 for v in p) for p in points): return ""
    except (KeyError,TypeError): return ""
    def xy(x,y): return 29+4*x,270-4*y
    def rect(x,y,w,h,color):
        left,top=xy(x,y+h)
        return f'<rect x="{left}" y="{top}" width="{w*4}" height="{h*4}" fill="{color}" stroke="#34515b"/>'
    def label(x,y,text,cls=""):
        a,b=xy(x,y)
        return f'<text x="{a}" y="{b}" class="{cls}" text-anchor="middle">{escape(text)}</text>'
    svg=[rect(0,0,96,60,"#f9faf6")]
    for x in range(0,97,12):
        a,b=xy(x,0)
        svg.extend([f'<path d="M{a} 30 V270" stroke="#dfe4df"/>',label(x,-4,str(x))])
    for y in range(0,61,10):
        a,b=xy(0,y)
        svg.extend([f'<path d="M29 {b} H413" stroke="#dfe4df"/>',label(-4,y,str(y))])
    svg.extend([rect(42,24,12,12,"#f2c9c0"),label(48,29,"boss")])
    (sx,sy),(dx,dy),(cx,cy)=points
    a,b=xy(sx+8,sy);c,d=xy(dx-9,dy)
    svg.append(f'<path d="M{a} {b} L{c} {d}" stroke="#bc5028" stroke-width="2" stroke-dasharray="5 3"/>')
    for (name,w,h,color,_),(x,y) in zip(parts,points):
        svg.extend([rect(x-w/2,y-h/2,w,h,color),label(x,y-1,name)])
    mx=sum(s[4]*p[0] for s,p in zip(parts,points))/96
    my=sum(s[4]*p[1] for s,p in zip(parts,points))/96
    a,b=xy(mx,my)
    svg.append(f'<circle cx="{a}" cy="{b}" r="4.5" fill="#172b37" stroke="white" stroke-width="1.2"/>')
    return ('<figure class="deck-figure"><svg viewBox="0 0 439 297" role="img" aria-label="Scaled optical deck layout in millimetres. Three packages and their optical path.">'+
            "".join(svg)+f'</svg><figcaption>Deck coordinates in mm. Dotted line = optical path. Center of mass (solid dot) = ({mx:.1f}, {my:.1f}) mm.</figcaption></figure>')


def network_table(data):
    try:
        values=[(key,data[key]["r_kohm"],data[key]["c_pf"]) for key in ("dim","bright")]
        if not all(type(v) in (int,float) and 0<v<1e6 for _,r,c in values for v in (r,c)): return ""
    except (TypeError,KeyError): return ""
    rows=[]
    for (key,r,c),imax,step in zip(values,(3.8,75),(.012,.24)):
        peak=.18+imax*r*1.02/1000
        codes=step*r*.98/1000*4096/3.3
        settle=math.log(100)*r*1.02*(8+1.1*c)/1000
        rise=math.log(9)*r*.98*(8+.9*c)/1000
        rows.append(f"<tr><td>{key}</td><td>{r:g} kΩ / {c:g} pF</td><td>{peak:.3f} V</td><td>{codes:.2f}</td><td>{settle:.2f} µs</td><td>{rise:.2f} µs</td></tr>")
    return '<div class="brief measurement"><table><caption>Worst-case analog performance from the saved component values</caption><thead><tr><th>Range</th><th>Feedback</th><th>Peak</th><th>ADC codes</th><th>Settling</th><th>Rise time</th></tr></thead><tbody>'+"".join(rows)+'</tbody></table></div>'


def engineering_view(ident,path):
    if ident not in ("deck","frontend") or not path.is_file(): return ""
    try: data=json.loads(path.read_text(encoding="utf-8-sig"))
    except (ValueError,TypeError): return ""
    return (deck_drawing if ident=="deck" else network_table)(data)


def chart(rows,harness):
    chart_rows=[]
    for model,key,result,n in rows:
        place=rank(rows,n)
        dest="runs/"+key+".html"
        timeouts=sum(c["stop"]=="time limit" for c in result["cases"])
        layers="/".join(map(str,result["inference"].get("gpu_layers",[])))
        detail=f" · {layers} layers on GPU" if layers else ""
        chart_rows.append(f'''<tr data-solved="{n}" data-name="{escape(model["name"],quote=True)}">
          <td class="rank">{place}</td><td>{link(dest,model["name"],"model")}<span class="quant">{escape(model["quant"])}{detail}</span></td>
          <td><div class="rate"><span class="track" aria-hidden="true"><span class="fill" style="width:{100*n/len(CASES):.3f}%"></span></span>{link(dest+"#cases",percent(n),"number")}</div></td>
          <td class="number">{n}/{len(CASES)}</td><td>{link(dest+"#runtime",f"{timeouts}/{len(CASES)}","rowlink")}</td></tr>''')
    return f'''<section data-board><div class="sectionhead"><h3>{escape(harness)}</h3><div class="chart-tools" aria-label="Sort models" hidden>
    <span>Sort</span><button data-sort="score" aria-pressed="true">Score</button><button data-sort="name" aria-pressed="false">Name</button></div></div>
    <div class="chart-wrap"><table class="chart" aria-label="{escape(harness)} leaderboard"><thead><tr><th>Rank</th><th>Model / quant</th><th>% resolved</th><th>Passed</th><th>Hit 8 min</th></tr></thead>
    <tbody>{''.join(chart_rows)}</tbody></table></div></section>'''


def matrix(rows):
    head="".join("<th>"+link("designs/"+c["id"]+".html",DETAIL[c["id"]][0])+"</th>" for c in CASES)
    body=[]
    for model,key,result,n in rows:
        dest="runs/"+key+".html"
        cells=[]
        for row in result["cases"]:
            ok=row["status"]=="resolved"
            cells.append("<td>"+link(dest+"#"+row["id"],"Pass" if ok else "Fail","outcome "+("pass" if ok else "fail"))+"</td>")
        body.append('<tr><th scope="row" class="first">'+link(dest,model["name"])+"<span class='quant'>"+escape(result["harness"])+"</span></th>"+"".join(cells)+"</tr>")
    return '<div class="matrix-wrap" tabindex="0" aria-label="Scrollable results matrix"><table class="matrix"><thead><tr><th class="first">Model</th>'+head+"</tr></thead><tbody>"+"".join(body)+"</tbody></table></div>"


def index(rows):
    charts=""
    for harness,label in (("pi","Pi"),("opencode","OpenCode")):
        subset=[r for r in rows if r[2]["harness"]==harness]
        if subset: charts+=chart(subset,label)
    designs="".join(f'<article class="design"><span class="eyebrow">{escape(c["discipline"])}</span>{link("designs/"+c["id"]+".html",c["title"])}<p>{DETAIL[c["id"]][1]}</p></article>' for c in CASES)
    updated=max((stamp(r[2]) for r in rows),default="awaiting full runs")
    content=f'''<div class="intro"><h1>SteveBench</h1><p>{escape(VOICE)}</p><div class="links">
    {link("#matrix","Case-by-case results")}{link(BLOB+"benchmark/README.md","Evaluation protocol")}{link(DOWNLOAD,"Download for Windows ↗")}</div></div>
    <section id="leaderboard"><span class="eyebrow">One-shot R&amp;D · v1</span><h2>RTX 4090 leaderboard</h2>
    <p class="section-note">Every model gets the same six designs, one prompt each. <strong>% resolved</strong> is the share that pass all five checks.</p>{charts}
    <p class="meta">8 minutes and 12 requests per design · 131,072-token context · Latest run {updated}</p></section>
    <section id="matrix" class="section"><h2>Case-by-case results</h2><p class="section-note">Open a result for the individual checks and the file the model submitted.</p>{matrix(rows)}</section>
    <section id="designs" class="section"><h2>The six designs</h2><div class="design-list">{designs}</div></section>
    <section id="method" class="method"><h3>How a design earns a pass</h3><p>The agent gets a brief, a clean workspace and tools. I grade its saved file against five checks. One failed check costs the design. One design is worth 16.7 percentage points on this set.</p><p>{link(BLOB+"benchmark/README.md","Budgets, grading and reproduction ↗")}</p></section>'''
    write_page("index.html","RTX 4090 leaderboard",VOICE,content)


def design_page(case):
    ident=case["id"]
    url=FROZEN+"benchmark/cases/"+ident+"/README.md"
    spec=(BENCH/"cases"/ident/"README.md").read_text(encoding="utf-8")
    checks="".join("<li><strong>"+escape(n)+".</strong> "+escape(note)+"</li>" for n,note in zip(case["checks"],PROBES[ident],strict=True))
    reference=FROZEN+"benchmark/reference/"+ident+"/"+case["artifact"]
    view=engineering_view(ident,BENCH/"reference"/ident/case["artifact"])
    if view: view="<section class='section'><h2>One passing design</h2>"+view+"</section>"
    content=f'''<p class="crumb">{link("../index.html#designs","← All designs")}</p><div class="subhead"><span class="eyebrow">{escape(case["discipline"])} · suite v1</span><h1>{escape(case["title"])}</h1></div>
    <div class="brief">{brief_html(spec)}</div>{view}<section class="method"><h3>Five acceptance checks</h3><ol>{checks}</ol><div class="links">
    {link(url,"Frozen brief ↗")}{link(FROZEN+"benchmark/judge.py","Executable grader ↗")}{link(reference,"Passing reference design ↗")}</div></section>'''
    write_page("designs/"+ident+".html",case["title"],DETAIL[ident][1],content)


def run_page(model,key,receipt,n):
    inf=receipt["inference"]
    placement=[]
    if inf.get("gpu_layers"): placement.append("/".join(map(str,inf["gpu_layers"]))+" layers offloaded")
    if inf.get("dedicated_gpu_bytes"): placement.append(f'{inf["dedicated_gpu_bytes"]/1024**3:.2f} GiB dedicated to the process at load')
    timing=""
    case_tokens={}
    timing_path=BENCH/"results"/key/"timing.json"
    if timing_path.is_file():
        speeds=json.loads(timing_path.read_text(encoding="utf-8"))
        timing=link(BLOB+"benchmark/results/"+key+"/timing.json",f'{speeds["median_tokens_per_second"]:g} generated tokens/s median across {speeds["sampled_requests"]} sampled requests')
        case_tokens=speeds.get("case_tokens",{})
    context=f'{receipt["protocol"]["context"]:,}-token window'
    if case_tokens:
        peak=max(c["peak_input"] for c in case_tokens.values())
        context+=f' · largest request {peak:,} input tokens'
    limits=sum(case["stop"]=="time limit" for case in receipt["cases"])
    sections=[]
    for spec,case in zip(CASES,receipt["cases"],strict=True):
        ok=case["status"]=="resolved"
        dest=BLOB+"benchmark/results/"+key+"/"+spec["id"]+"/submission/"+spec["artifact"]
        artifact=link(dest,spec["artifact"]+" ↗") if case.get("artifact_sha256") else "No artifact saved"
        trace=link(BLOB+"benchmark/results/"+key+"/"+spec["id"]+"/activity.json","Tool and reply log ↗")
        replay=("<p>Replay from the checkout</p><pre><code>python -B benchmark/replay.py "+spec["id"]+" benchmark/results/"+key+"/"+spec["id"]+"/submission</code></pre>") if case.get("artifact_sha256") else ""
        checks="".join("<li>"+badge(value,("✓ " if value else "× ")+label)+"</li>" for label,value in case["checks"].items())
        view=engineering_view(spec["id"],BENCH/"results"/key/spec["id"]/"submission"/spec["artifact"])
        if spec["id"] in case_tokens:
            counts=case_tokens[spec["id"]]
            tokens=f'{counts["peak_input"]:,} peak input tokens · ≥{counts["generated_at_least"]:,} generated tokens'
        else:
            tokens=f'{case["peak_input"]:,} peak reported input tokens' if case["peak_input"] else "Input tokens unreported"
        sections.append(f'''<details id="{spec["id"]}" class="case"{" open" if spec["id"]=="deck" else ""}><summary><strong>{escape(spec["title"])}</strong>{badge(ok)} <span class="track-label">{sum(case["checks"].values())}/5 checks</span></summary>
        <ul class="checks">{checks}</ul><p>{case["requests"]} model request{'s' if case['requests']!=1 else ''} · {case["tools"]} tool call{'s' if case['tools']!=1 else ''} · {tokens} · {case["seconds"]:.1f} seconds · {escape(case["stop"])}</p>
        {view}<div class="links">{link("../designs/"+spec["id"]+".html","Read the design brief")}{trace}<span>{artifact}</span></div>{replay}</details>''')
    receipt_link=link(BLOB+"benchmark/results/"+key+"/receipt.json","Raw run receipt ↗")
    if model.get("profile"):
        selector="--models "+model["profile"]
        setup="The pinned profile loads the model, recovery adapter and lookup table from your library."
    else:
        selector=f'--weights "C:/models/model.gguf" --server-model "{receipt["model"]}"'
        setup="Replace the GGUF path with the local file matching the weight hash below."
    command=f'python -B benchmark/run.py {selector} --harness {receipt["harness"]} --out {key}-run'
    content=f'''<p class="crumb">{link("../index.html#leaderboard","← Leaderboard")}</p><div class="subhead">
    <span class="eyebrow">{escape(receipt["harness"])} {escape(receipt["harness_version"])} · {stamp(receipt)}</span><h1>{escape(model["name"])}</h1>
    <p class="score"><strong>{percent(n)} resolved</strong> · {n} of {len(CASES)} designs</p><p>{escape(model["quant"])} · NVIDIA RTX 4090 · {escape(inf["backend"])}</p>
    <p class="meta">{escape(" · ".join(placement))} · {context}</p><p id="runtime">{timing+(" · " if timing else "")}{limits}/{len(CASES)} attempts reached the time limit.</p><div class="links">{receipt_link}{link(model["source"],"Model source ↗")}{link(FROZEN+"benchmark/suite.json","Suite "+receipt["suite_sha256"][:12]+" ↗")}</div></div>
    <section id="cases" class="section"><h2>Submitted designs</h2><p class="section-note">Expand a design to inspect the recorded checks.</p>{''.join(sections)}</section>
    <section class="method"><h3>Re-run this model</h3><p>{link(BLOB+"distribution/RUNNING.md","Set up the local runtime")} and run this from the checkout. {setup}</p>
    <pre><code>{escape(command)}</code></pre><p>Weight SHA-256</p><pre><code>{escape(inf["weight_sha256"])}</code></pre></section>'''
    write_page("runs/"+key+".html",model["name"]+" results",f"{percent(n)} resolved on the six-design set.",content)


def main():
    rows=board_rows()
    for case in CASES: design_page(case)
    for row in rows: run_page(*row)
    index(rows)
    readme(rows)
    print(f"Rendered {len(rows)} completed runs and {len(CASES)} design briefs. Suite {fingerprint()[:12]}")


if __name__=="__main__":
    main()
