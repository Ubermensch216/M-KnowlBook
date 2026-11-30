# How far can the local model go with better prompting? Test set = poc2's reworded notes (A2).
# Few-shot examples use mechanisms that are NOT in the test set. No variant was tuned on the results; every variant is reported.
import sys, re, json, time, random, statistics
MODEL = sys.argv[1] if len(sys.argv) > 1 else "gemma4:e2b"
src = open("poc2_reworded_tag_judge.py", encoding="utf-8").read().split("emb([\"준비\"])")[0]
exec(src)                                   # PAIRS, D, B2, notes, T, post, emb, cos, rank
random.seed(7)
def chat(sysm, user, schema, think=False, n=200):
    t = time.time()
    r = post("/api/chat", {"model": MODEL, "stream": False, "think": think, "options": {"temperature": 0, "num_predict": 2500 if think else n},
        "messages": [{"role": "system", "content": sysm}] + user, "format": schema}, t=600)
    try: v = json.loads(r["message"]["content"])
    except Exception: v = None
    return v, time.time() - t
U = lambda s: {"role": "user", "content": s}
A = lambda o: {"role": "assistant", "content": json.dumps(o, ensure_ascii=False)}
def obj(**k): return {"type": "object", "properties": k, "required": list(k)}
E, _ = emb(T)

# --- principle extraction -------------------------------------------------
SYS0 = "너는 메모에서 분야와 무관한 작동 원리를 뽑는다. 원문에 나온 사물·직업·분야 이름을 쓰지 말고, '무엇이 어떻게 되면 어떤 결과가 생긴다'는 추상적 인과 구조를 한국어 한 문장으로 쓴다."
SHOT = [U("배는 무거운 짐을 바닥에 실어야 파도에 뒤집히지 않는다."), A({"principle": "무게 중심을 낮추면 외부의 흔들림에도 안정을 유지한다"}),
        U("창업 초기에 고정비를 낮춘 회사가 불황을 넘겼다."), A({"principle": "고정된 부담을 낮추면 외부의 충격에도 안정을 유지한다"}),
        U("오래 쓰지 않은 외국어는 입에서 나오지 않는다."), A({"principle": "쓰지 않는 능력은 점차 사라진다"})]
S1 = obj(principle={"type": "string"})
def principles(name, shots, think):
    P, L = [], []
    for x in T:
        v, s = chat(SYS0, shots + [U(x)], S1, think); L.append(s); P.append((v or {}).get("principle") or x)
    EP, _ = emb(P); print(f"[{name}] sec/call median {statistics.median(L):.1f}", flush=True)
    rank(EP, name); rank([[a + b for a, b in zip(x, y)] for x, y in zip(E, EP)], name + " + raw")
    # E2 formula of the plan: search by principle, but only among notes that are NOT topically close (body percentile <= 0.7)
    hit = 0
    for i in range(24):
        o = [k for k in range(len(T)) if k != i]; o.sort(key=lambda k: cos(E[i], E[k])); far = o[:int(len(o) * .7)]
        far.sort(key=lambda k: -cos(EP[i], EP[k])); hit += (i ^ 1) in far[:5]
    print(f"   E2 formula hit@5 {hit}/24", flush=True)
    return P
P0 = principles("P0 zero-shot", [], False)
P1 = principles("P1 few-shot", SHOT, False)

# --- pair judging ---------------------------------------------------------
pos = [(2*i, 2*i+1) for i in range(12)]
topic = [(i, 24+i) for i in range(0, 24, 2)]
wrong = [(2*i, (2*i+7) % 24) for i in range(12)]
def auc(p, n): return sum((a > b) + .5*(a == b) for a in p for b in n) / (len(p)*len(n))
def ci(p, n):
    v = sorted(auc(random.choices(p, k=len(p)), random.choices(n, k=len(n))) for _ in range(2000)); return v[50], v[1949]
JS = "두 메모의 소재가 아니라 작동 원리(인과 구조)를 비교한다. 원리가 같으면 10, 소재만 같거나 무관하면 0에 가깝게 0~10 정수를 준다."
JSHOT = [U("메모1: 배는 무거운 짐을 바닥에 실어야 파도에 뒤집히지 않는다.\n메모2: 창업 초기에 고정비를 낮춘 회사가 불황을 넘겼다."), A({"score": 9}),
         U("메모1: 배는 무거운 짐을 바닥에 실어야 파도에 뒤집히지 않는다.\n메모2: 배는 나무나 강철로 만든다."), A({"score": 0}),
         U("메모1: 오래 쓰지 않은 외국어는 입에서 나오지 않는다.\n메모2: 창업 초기에 고정비를 낮춘 회사가 불황을 넘겼다."), A({"score": 1})]
def run(name, fn):
    t = time.time(); r = [[fn(a, b) for a, b in g] for g in (pos, topic, wrong)]; n = r[1] + r[2]; lo, hi = ci(r[0], n)
    print(f"[{name}] AUC {auc(r[0], n):.3f} (95% {lo:.2f}~{hi:.2f}) vs same-topic {auc(r[0], r[1]):.3f} vs mismatched {auc(r[0], r[2]):.3f} sec/call {(time.time()-t)/36:.1f}", flush=True)
    print("   ", r, flush=True)
def score(shots, think, key=None):
    def f(a, b):
        v, _ = chat(JS, shots + [U(f"메모1: {T[a]}\n메모2: {T[b]}")], obj(score={"type": "integer"}), think)
        return v["score"] if v and isinstance(v.get("score"), int) else 0
    return f
run("J1 few-shot", score(JSHOT, False))
def steps(a, b):
    v, _ = chat(JS + " 먼저 각 메모의 원인과 결과를 적고, 그다음 점수를 준다.", [U(f"메모1: {T[a]}\n메모2: {T[b]}")],
        obj(structure1={"type": "string"}, structure2={"type": "string"}, difference={"type": "string"}, score={"type": "integer"}), False, 400)
    return v["score"] if v and isinstance(v.get("score"), int) else 0
run("J2 write structure first", steps)
run("J0 embedding of raw text", lambda a, b: cos(E[a], E[b]))
EP1, _ = emb(P1); run("J0' embedding of P1 principle", lambda a, b: cos(EP1[a], EP1[b]))
run("J3 thinking", score(JSHOT, True))
