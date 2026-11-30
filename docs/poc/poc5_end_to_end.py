# Whole nightly pipeline on the held-out notes: candidates (raw top k + principle top k) -> J2 judge -> keep score >= 8.
# One query per pair (12 queries). Threshold 8 and the prompts are frozen from poc3/poc4.
import sys, time
src4 = open("poc4_heldout.py", encoding="utf-8").read()
exec(src4.split('print("== HELD-OUT"')[0])
L, P1 = [], []
for x in T:
    v, s = chat(SYS0, SHOT + [U(x)], S1); P1.append((v or {}).get("principle") or x)
EP, _ = emb(P1)
PART = open("poc3_local_llm_prompting.py", encoding="utf-8").read()
exec(PART[PART.index("# --- pair judging"):PART.index('run("J1 few-shot"')])
exec(PART[PART.index("def steps(a, b):"):PART.index('run("J2 write')])
def top(V, i, k): return sorted([j for j in range(len(T)) if j != i], key=lambda j: -cos(V[i], V[j]))[:k]
def union(i, k): return list(dict.fromkeys(top(E, i, k) + top(EP, i, k)))
for k in (5, 10): print(f"reach k={k}: {sum((i^1) in union(i,k) for i in range(24))}/24, avg candidates {sum(len(union(i,k)) for i in range(24))/24:.1f}", flush=True)
t = time.time(); calls = keep = good = 0; chance = []
for i in range(0, 24, 2):
    c = union(i, 5); s = [steps(i, j) for j in c]; calls += len(c); k = [j for j, v in zip(c, s) if v >= 8]
    keep += len(k); good += (i ^ 1) in k; chance.append(1 / len(c))
    print(i // 2, "reach", (i ^ 1) in c, "kept", [("TRUE" if j == (i ^ 1) else T[j][:22]) for j in k], flush=True)
print(f"12 queries: {calls} judged, {keep} kept, {good} true. precision {good}/{keep}; before judging: {sum((i^1) in union(i,5) for i in range(0,24,2))}/{calls}; sec/call {(time.time()-t)/calls:.1f}")
