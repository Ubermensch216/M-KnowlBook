"""M0 gates G1a / G2a on the local model. Resumable: every LLM answer is cached in results/<model>/cache.json.
usage: python run_m0.py g1a|g2a|report [model]"""
import sys, json, math, random, time, urllib.request, pathlib, hashlib
sys.stdout.reconfigure(encoding="utf-8")
from data import *
CMD = sys.argv[1]; MODEL = sys.argv[2] if len(sys.argv) > 2 else "gemma4:e2b"
OUT = pathlib.Path(__file__).parent / "results" / MODEL.replace(":", "_"); OUT.mkdir(parents=True, exist_ok=True)
CF = OUT / "cache.json"; CACHE = json.loads(CF.read_text("utf-8")) if CF.exists() else {}
K = 8                                                       # frozen threshold
def post(p, b, t=600):
    return json.load(urllib.request.urlopen(urllib.request.Request("http://127.0.0.1:11434" + p, json.dumps(b).encode(), {"Content-Type": "application/json"}), timeout=t))
def emb(x): return post("/api/embed", {"model": "bge-m3", "input": x})["embeddings"]
def cos(a, b): return sum(x*y for x, y in zip(a, b)) / math.sqrt(sum(x*x for x in a) * sum(y*y for y in b))
def obj(**k): return {"type": "object", "properties": k, "required": list(k)}
def chat(messages, schema, n):
    key = hashlib.sha256(json.dumps([MODEL, messages, schema, n], ensure_ascii=False).encode()).hexdigest()
    if key not in CACHE:
        t = time.time(); r = post("/api/chat", {"model": MODEL, "stream": False, "think": False, "options": {"temperature": 0, "num_predict": n}, "messages": messages, "format": schema})
        try: v = json.loads(r["message"]["content"])
        except Exception: v = None
        CACHE[key] = {"v": v, "s": time.time() - t}; CF.write_text(json.dumps(CACHE, ensure_ascii=False), "utf-8")
    return CACHE[key]
U = lambda s: {"role": "user", "content": s}
A = lambda o: {"role": "assistant", "content": json.dumps(o, ensure_ascii=False)}
S = lambda s: {"role": "system", "content": s}
# prompts frozen from poc3 (byte for byte)
SYS0 = "너는 메모에서 분야와 무관한 작동 원리를 뽑는다. 원문에 나온 사물·직업·분야 이름을 쓰지 말고, '무엇이 어떻게 되면 어떤 결과가 생긴다'는 추상적 인과 구조를 한국어 한 문장으로 쓴다."
SHOT = [U("배는 무거운 짐을 바닥에 실어야 파도에 뒤집히지 않는다."), A({"principle": "무게 중심을 낮추면 외부의 흔들림에도 안정을 유지한다"}),
        U("창업 초기에 고정비를 낮춘 회사가 불황을 넘겼다."), A({"principle": "고정된 부담을 낮추면 외부의 충격에도 안정을 유지한다"}),
        U("오래 쓰지 않은 외국어는 입에서 나오지 않는다."), A({"principle": "쓰지 않는 능력은 점차 사라진다"})]
JS = "두 메모의 소재가 아니라 작동 원리(인과 구조)를 비교한다. 원리가 같으면 10, 소재만 같거나 무관하면 0에 가깝게 0~10 정수를 준다."
def principle(x): return (chat([S(SYS0)] + SHOT + [U(x)], obj(principle={"type": "string"}), 200)["v"] or {}).get("principle") or x
def steps(a, b):
    r = chat([S(JS + " 먼저 각 메모의 원인과 결과를 적고, 그다음 점수를 준다."), U(f"메모1: {a}\n메모2: {b}")],
             obj(structure1={"type": "string"}, structure2={"type": "string"}, difference={"type": "string"}, score={"type": "integer"}), 400)
    v = r["v"]; return (v["score"] if v and isinstance(v.get("score"), int) else 0), r["s"]
def boot(f, items, n=2000):
    rnd = random.Random(1); v = sorted(x for x in (f([rnd.choice(items) for _ in items]) for _ in range(n)) if x == x); return v[int(.025*len(v))], v[int(.975*len(v))-1]

def g1a():
    T = [x for p in PAIRS for x in p]; E = emb(T); P = [principle(x) for x in T]; EP = emb(P)
    def top(V, i, k): return sorted([j for j in range(80) if j != i], key=lambda j: -cos(V[i], V[j]))[:k]
    def union(i, k): return list(dict.fromkeys(top(E, i, k) + top(EP, i, k)))
    for name, V in (("raw", E), ("principle few-shot", EP)):
        R = [top(V, i, 79).index(i ^ 1) + 1 for i in range(80)]
        print(f"{name}: hit@1 {sum(r<=1 for r in R)}/80 hit@5 {sum(r<=5 for r in R)}/80 hit@10 {sum(r<=10 for r in R)}/80 MRR {sum(1/r for r in R)/80:.3f}  (chance hit@5 {80*5/79:.1f})")
    rows = []
    for n, i in enumerate(range(0, 80, 2)):
        for j in union(i, 10):
            s, sec = steps(T[i], T[j]); rows.append(dict(q=n, i=i, j=j, true=j == (i ^ 1), score=s, sec=sec, k5=j in union(i, 5)))
        if n % 5 == 4: print("  queries", n + 1, "rows", len(rows), flush=True)
    (OUT / "g1a.json").write_text(json.dumps(dict(T=T, P=P, rows=rows), ensure_ascii=False, indent=0), "utf-8"); report()

def report():
    d = json.loads((OUT / "g1a.json").read_text("utf-8")); T = d["T"]
    for label, rows in (("k=5 (primary)", [r for r in d["rows"] if r["k5"]]), ("k=10", d["rows"])):
        Q = [[r for r in rows if r["q"] == q] for q in range(40)]
        def prec(qs): k = [r for q in qs for r in q if r["score"] >= K]; return sum(r["true"] for r in k) / len(k) if k else float("nan")
        def base(qs): k = [r for q in qs for r in q]; return sum(r["true"] for r in k) / len(k)
        def lift(qs): b = base(qs); return prec(qs) / b if b else float("nan")
        kept = [r for r in rows if r["score"] >= K]; reach = sum(r["true"] for r in rows); good = sum(r["true"] for r in kept)
        pos = [r["score"] for r in rows if r["true"]]; neg = [r["score"] for r in rows if not r["true"]]
        auc = lambda qs: (lambda p, n: sum((a > b) + .5*(a == b) for a in p for b in n) / (len(p)*len(n)) if p and n else float("nan"))([r["score"] for q in qs for r in q if r["true"]], [r["score"] for q in qs for r in q if not r["true"]])
        print(f"\n[{label}] judged {len(rows)} (avg {len(rows)/40:.1f}/card), sec/pair median {sorted(r['sec'] for r in rows)[len(rows)//2]:.1f}")
        print(f"  reach {reach}/40  (chance {len(rows)/79:.1f})   base precision {base(Q):.3f}")
        print(f"  kept {len(kept)}, true {good}: precision {prec(Q):.3f}, LIFT {lift(Q):.2f} (95% {boot(lift, Q)[0]:.2f}~{boot(lift, Q)[1]:.2f}) -> gate 3.0 {'PASS' if lift(Q) >= 3 else 'FAIL'}")
        print(f"  retained {good}/{reach}; false keep {sum(s >= K for s in neg)}/{len(neg)} = {sum(s >= K for s in neg)/len(neg):.2f}; AUC inside candidates {auc(Q):.3f} (95% {boot(auc, Q)[0]:.2f}~{boot(auc, Q)[1]:.2f}); vs random pair x{prec(Q)*79:.1f}")
    # blind review sheet: 12 kept, 12 rejected, 12 random pairs; designed pairs excluded; key in a separate file
    rnd = random.Random(11); rows = [r for r in d["rows"] if not r["true"]]
    pick = [(r["i"], r["j"], "kept") for r in rnd.sample([r for r in rows if r["score"] >= K], 12)] + [(r["i"], r["j"], "rejected") for r in rnd.sample([r for r in rows if r["score"] < K], 12)]
    while len(pick) < 36:
        a, b = rnd.sample(range(80), 2)
        if a // 2 != b // 2 and all({a, b} != {x, y} for x, y, _ in pick): pick.append((a, b, "random"))
    rnd.shuffle(pick)
    md = "# 눈가림 검토지\n\n각 짝을 읽고 **대국에 나왔다면 뭔가 쓸 말이 있었을지**만 판단해 `[ ]`에 o 또는 x를 적어 주세요. 정답은 없습니다. 어느 방법이 고른 짝인지는 일부러 숨겼습니다(answer key: review_key.json, 다 적은 뒤에 열기).\n\n"
    for n, (a, b, _) in enumerate(pick, 1): md += f"**{n}.** [ ]\n- {T[a]}\n- {T[b]}\n\n"
    (OUT / "review_sheet.md").write_text(md, "utf-8"); (OUT / "review_key.json").write_text(json.dumps([p[2] for p in pick]), "utf-8")

def g2a():
    claims = [c for c, _ in CARDS]; limits = [l for _, l in CARDS]; B = CONFLICT + SUPPORT + UNRELATED
    EC, EL, EB = emb(claims), emb(limits), emb(B)
    for name, V in (("claim~B (baseline)", EC), ("limits~B (plan 4.5)", EL)):
        hit, above = [], []
        for i in range(20):
            s = [cos(V[i], e) for e in EB]; order = sorted(range(60), key=lambda j: -s[j]); hit.append(i in order[:5]); above.append(s[i] > s[20 + i])
        lo, hi = boot(lambda z: sum(z) / len(z), above)
        print(f"{name}: conflict in top5 {sum(hit)}/20 (chance 1.7; support in top5 counted separately)  conflict above same-topic support {sum(above)}/20 = {sum(above)/20:.0%} (95% {lo:.0%}~{hi:.0%})", flush=True)
    sysm = "주장과 관찰을 비교한다. 관찰이 주장을 반박하거나 주장이 성립하지 않는 경우를 보여 주면 10, 주장을 뒷받침하면 0에 가깝게 0~10 정수를 준다. 먼저 주장과 관찰의 원인과 결과를 적고, 그다음 점수를 준다."
    sc = []
    for group in (CONFLICT, SUPPORT):
        row = []
        for i in range(20):
            v = chat([S(sysm), U(f"주장: {claims[i]}\n관찰: {group[i]}")], obj(structure1={"type": "string"}, structure2={"type": "string"}, difference={"type": "string"}, score={"type": "integer"}), 400)["v"]
            row.append(v["score"] if v and isinstance(v.get("score"), int) else 0)
        sc.append(row)
    auc = lambda z: sum((a > b) + .5*(a == b) for a, _ in z for _, b in z) / len(z)**2
    z = list(zip(*sc)); print("LLM conflict vs support AUC", round(auc(z), 3), "95%", [round(x, 2) for x in boot(auc, z)], "\n conflict", sc[0], "\n support ", sc[1])
{"g1a": g1a, "g2a": g2a, "report": report}[CMD]()
