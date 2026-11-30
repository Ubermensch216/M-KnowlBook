# Held-out check: new notes and new mechanisms, prompts frozen from poc3 (nothing here was used to choose them).
# Stage 1: retrieval + judging. Stage 2 (argv "slow"): rerank of the top 5 and the thinking judge.
import sys, json, random, statistics, time
SLOW = "slow" in sys.argv; sys.argv = [sys.argv[0]]
exec(open("poc3_local_llm_prompting.py", encoding="utf-8").read().split("E, _ = emb(T)")[0])
PART = open("poc3_local_llm_prompting.py", encoding="utf-8").read()
exec(PART[PART.index("# --- principle extraction"):PART.index("P0 = principles(")])
H = [
("장거리 주자는 초반에 힘을 아껴야 끝까지 간다고 한다. 빨리 앞선 사람이 먼저 무너졌다.","대출로 매장을 단숨에 늘린 식당은 삼 년을 못 버텼다. 천천히 넓힌 옆 가게는 아직 있다."),
("우물 안 물을 다 같이 퍼 쓰는데 아끼는 사람만 손해라 결국 말라 버렸다.","누구나 회의를 잡을 수 있는 회사에서 모두의 시간이 사라졌다. 거절하는 사람만 눈치를 봤다."),
("뿌리가 얕은 나무는 물을 자주 준 화분에서 나온다. 목말라 봐야 깊이 내린다.","아이의 숙제를 대신 봐주던 부모가 손을 떼자 아이가 스스로 답을 찾는 법을 익혔다."),
("지도를 너무 자세히 그리면 땅만큼 커져서 쓸모가 없다.","보고서에 모든 수치를 넣었더니 아무도 결정하지 못했다."),
("철새 떼의 맨 앞자리는 돌아가며 맡는다. 바람을 혼자 맞으면 오래 못 난다.","당직을 한 사람에게 몰아준 병동에서 그 간호사가 먼저 쓰러졌다. 순번을 정하자 모두 버텼다."),
("고양이를 없앤 섬에서 쥐가 늘어 새알이 사라졌다.","잔소리하던 선배를 내보냈더니 사소한 실수가 퍼져 정작 신입들이 그만두었다."),
("한번 구부러진 길로 물이 흐르면 그 길이 점점 깊어져 강은 다른 데로 가지 못한다.","처음 배운 자판 배열이 불편해도 모두 거기에 익숙해져 더 나은 배열이 나와도 바꾸지 못했다."),
("백신은 약한 적을 미리 만나게 해 진짜 적을 알아보게 한다.","면접 전에 일부러 까다로운 질문을 받아 본 친구는 본 자리에서 흔들리지 않았다."),
("꽃은 벌에게 꿀을 주고 벌은 꽃가루를 옮긴다. 어느 쪽도 상대를 위해 한 일이 아니다.","빵집 주인이 새벽에 일어나는 것은 나를 위해서가 아닌데 내 아침이 차려진다."),
("배의 판자를 하나씩 모두 갈아 끼워도 사람들은 같은 배라고 부른다.","창업 구성원이 다 떠난 밴드인데 관객은 여전히 그 밴드의 노래라며 운다."),
("어두운 방에서 촛불 하나는 눈부시지만 대낮에는 켜진 줄도 모른다.","월급이 적을 때의 십만 원은 잊히지 않는데 지금은 같은 돈이 들어와도 모른다."),
("별을 똑바로 보면 안 보이고 살짝 옆을 보면 보인다.","행복해지려고 애쓴 해보다 남의 일을 돕느라 바빴던 해가 돌아보니 행복했다."),
]
HD = ["마라톤의 거리는 42.195킬로미터다.","식당을 열려면 영업 신고를 해야 한다.","우물은 지하수를 끌어 쓰는 시설이다.","회의실은 예약 시스템으로 잡는다.","나무의 뿌리는 물과 무기질을 흡수한다.","숙제는 학교마다 양이 다르다.","지도에는 축척과 방위가 표시된다.","보고서는 서론, 본론, 결론으로 나뉜다.","철새는 계절에 따라 이동한다.","병동은 진료과에 따라 나뉜다.","고양이는 야행성 동물이다.","신입 사원은 입사 교육을 받는다.","강은 바다로 흘러간다.","자판 배열에는 여러 종류가 있다.","백신은 냉장 보관한다.","면접은 보통 여러 차례 진행된다.","꽃은 종자식물의 생식 기관이다.","빵은 밀가루를 발효해 굽는다.","배는 나무나 강철로 만든다.","밴드는 보컬과 악기 연주자로 이루어진다.","초는 파라핀으로 만든다.","월급은 매달 정해진 날에 지급된다.","별은 스스로 빛을 낸다.","행복 지수는 나라마다 다르다."]
notes = [(i, x) for i, p in enumerate(H) for x in p] + [(-1, d) for d in HD]
T = [n[1] for n in notes]; D = HD
E, _ = emb(T)
print("== HELD-OUT", MODEL); rank(E, "raw embedding")
P0 = principles("P0 zero-shot", [], False); P1 = principles("P1 few-shot", SHOT, False)
for i in range(24): print("  ", i//2, P1[i])
EP, _ = emb(P1)
# alternatives to the plan's cut-off: drop only the k topically nearest notes, then search by principle
for k in (1, 2, 3, 5):
    h = 0
    for i in range(24):
        o = sorted([j for j in range(len(T)) if j != i], key=lambda j: -cos(E[i], E[j]))[k:]
        h += (i ^ 1) in sorted(o, key=lambda j: -cos(EP[i], EP[j]))[:5]
    print(f"  drop {k} topical neighbours -> hit@5 {h}/24")
h = sum((i ^ 1) in sorted([j for j in range(24) if j != i], key=lambda j: -cos(EP[i], EP[j]))[:5] for i in range(24))
print(f"  if fact-only notes are never turned into cards (24 principle notes only): hit@5 {h}/24 (chance {24*5/23:.1f})", flush=True)
exec(PART[PART.index("# --- pair judging"):PART.index('run("J1 few-shot"')])
exec(PART[PART.index("def steps(a, b):"):PART.index('run("J2 write')])
run("J2 write structure first", steps)
if SLOW:
    run("J3 thinking", score(JSHOT, True))
    R = []; t = time.time()
    for i in range(24):
        c = sorted([j for j in range(len(T)) if j != i], key=lambda j: -cos(EP[i], EP[j]))[:5]
        o = sorted(c, key=lambda j: (-steps(i, j), c.index(j))); R.append((o.index(i ^ 1) + 1) if (i ^ 1) in o else 0)
    print(f"rerank top5 by J2: hit@1 {sum(r == 1 for r in R)}/24 of {sum(r > 0 for r in R)} reachable; before: {sum(sorted([j for j in range(len(T)) if j != i], key=lambda j: -cos(EP[i], EP[j]))[0] == (i ^ 1) for i in range(24))}/24; min {(time.time()-t)/60:.1f}", R, flush=True)
