import re,sys,json,time,random
src=open("poc1_raw_vs_local_principle.py",encoding="utf-8").read().split("emb([\"준비\"])")[0]
exec(src)
# B side reworded: different syntax/vocabulary, same mechanism, more like a real reading memo
B2=["교육청이 성적표로 선생님을 줄 세웠더니 몇 년 뒤 성적표는 아무것도 알려주지 못하는 종이가 됐다. 요령 좋은 쪽만 남았으니까.",
"정부가 번번이 은행을 살려준 게 문제였다. 2008년의 규모는 그동안 미뤄둔 청구서의 합계 같다.",
"컴플라이언스팀이 깐깐해진 뒤 사고는 안 줄고 좋은 사람들이 먼저 사표를 냈다.",
"이메일 덕에 편지 쓸 때보다 여유로워질 줄 알았는데, 하루에 처리할 연락의 양이 열 배가 됐다.",
"회고 문화가 있는 팀이 큰 사고에서 더 빨리 일어섰다고 한다. 평소 자잘하게 깨져본 덕이라는 해석이 인상적이다.",
"하이에크: 누구도 전체를 모르는데 값 하나에 모두의 사정이 담긴다.",
"화가는 종이의 반을 비워두었다. 거기에 안개와 강이 보였다.",
"은행이 위험하다는 말만으로도 은행은 위험해진다. 줄이 길어질수록 줄을 설 이유가 생긴다.",
"같은 학교, 같은 컨설팅 회사 출신 임원들. 아무도 반대 질문을 하지 않았고 그 인수는 회사를 무너뜨렸다.",
"린 스타트업의 핵심은 엉성한 걸 빨리 보여주고 혼나는 것이라고 나는 읽었다.",
"판사는 조문에서 답을 꺼내는 게 아니라 조문이 허락하지 않는 답을 버린다.",
"소네트 열네 줄이라는 감옥 덕분에 셰익스피어는 더 멀리 갔다."]
notes=[]
for i,(a,_) in enumerate(PAIRS): notes+=[(i,a),(i,B2[i])]
for d in D: notes.append((-1,d))
T=[n[1] for n in notes]
emb(["준비"]); E,_=emb(T); rank(E,"A2 raw reworded")
# strong-model principles written by hand with both sides known -> upper bound only
PR=["선택 압력이 지표에 적응한 것만 남겨 그 수단의 효력이 사라진다","측정 지표가 목표가 되자 지표에 적응한 것만 남아 지표의 의미가 사라진다",
"작은 손실을 계속 막으면 위험이 쌓여 더 큰 붕괴가 온다","작은 실패를 매번 구제하면 부실이 누적되어 큰 붕괴로 돌아온다",
"방어 체계가 아군과 적을 구별하지 못하면 자신을 해친다","통제 체계가 선의와 악의를 구별하지 못하면 지켜야 할 것을 먼저 잃는다",
"용량을 늘리면 수요가 따라 늘어 개선 효과가 상쇄된다","처리 효율을 높이면 수요가 늘어 절감 효과가 사라진다",
"감당할 수 있는 작은 손상은 회복 과정에서 더 강하게 만든다","작은 실패의 반복과 회복이 큰 충격에 대한 강인함을 만든다",
"단순한 규칙을 따르는 개체들의 상호작용에서 전체의 지능이 창발한다","부분만 아는 개체들의 상호작용에서 전체 정보가 집약되어 질서가 창발한다",
"비어 있음이 있어야 있는 것이 드러난다","비움이 있는 것의 의미를 만든다",
"결과가 원인을 강화하는 양의 되먹임으로 변화가 가속된다","예상이 행동을 낳고 행동이 예상을 강화하는 양의 되먹임으로 변화가 가속된다",
"동질성은 하나의 충격에 전체가 무너지게 한다","동질성은 같은 맹점을 공유하게 하여 하나의 오류에 전체가 무너지게 한다",
"불완전한 시도를 먼저 하고 외부 반응으로 교정하며 나아진다","불완전한 것을 빨리 내놓고 외부 반응으로 교정하며 나아진다",
"구체적 답이 아니라 벗어나지 않게 하는 기준을 제공한다","답을 정해주는 것이 아니라 벗어난 답을 걸러내는 기준으로 작동한다",
"스스로 줄이고 묶는 제약이 더 큰 자유를 낳는다","엄격한 제약이 오히려 더 큰 자유를 낳는다"]
EP,_=emb(PR); EP=EP+E[24:]
rank(EP,"D hand principle (upper bound)")
# closed-vocabulary mechanism tagging by local model
TAGS={"지표의 왜곡":"지표나 선택압에 적응한 것만 남아 수단이 효력을 잃음","누적된 취약성":"작은 문제를 막아 큰 붕괴를 키움","식별 실패":"아군과 적을 구별 못해 자신을 해침","유발 수요":"용량·효율을 늘리면 수요가 늘어 상쇄","반취약성":"작은 손상과 회복이 더 강하게 만듦","창발":"단순한 개체의 상호작용이 전체의 질서를 만듦","여백":"비움이 있는 것을 드러냄","양의 되먹임":"결과가 원인을 강화해 가속","동질성의 위험":"다양성이 없어 한 번에 무너짐","반복 교정":"불완전한 시도와 반응으로 개선","경계로서의 기준":"답이 아니라 벗어나지 않게 하는 기준","제약이 낳는 자유":"제약·절제가 자유를 키움","해당 없음":"사실·정의·설명일 뿐 작동 원리가 없음"}
SYS="메모의 작동 원리를 다음 목록에서 하나만 고른다. 목록: "+"; ".join(f"{k}={v}" for k,v in TAGS.items())
keys=list(TAGS); ok=0; okd=0; tags=[]; t0=time.time()
for i,x in enumerate(T):
    r=post("/api/chat",{"model":"gemma4:e2b","stream":False,"think":False,"options":{"temperature":0,"num_predict":40},"messages":[{"role":"system","content":SYS},{"role":"user","content":x}],"format":{"type":"object","properties":{"tag":{"type":"string","enum":keys}},"required":["tag"]}})
    try:g=json.loads(r["message"]["content"])["tag"]
    except Exception:g="?"
    tags.append(g)
    if i<24: ok+= g==keys[i//2]
    else: okd+= g=="해당 없음"
print("tagging: principle notes",ok,"/24  distractors->none",okd,"/24  sec/call",round((time.time()-t0)/len(T),2),flush=True)
print(" pair agreement",sum(tags[2*i]==tags[2*i+1] for i in range(12)),"/12")
# pair judge by local model
J="두 메모가 겉 소재는 달라도 같은 작동 원리(인과 구조)를 공유하면 score를 높게(8~10), 소재만 비슷하거나 무관하면 낮게(0~2) 준다."
def judge(a,b):
    r=post("/api/chat",{"model":"gemma4:e2b","stream":False,"think":False,"options":{"temperature":0,"num_predict":30},"messages":[{"role":"system","content":J},{"role":"user","content":f"메모1: {a}\n메모2: {b}"}],"format":{"type":"object","properties":{"score":{"type":"integer"}},"required":["score"]}})
    try:return json.loads(r["message"]["content"])["score"]
    except Exception:return -1
t0=time.time()
pos=[judge(T[2*i],T[2*i+1]) for i in range(12)]
topic=[judge(T[i],D[i]) for i in range(0,24,2)]
wrong=[judge(T[2*i],T[(2*i+7)%24]) for i in range(12)]
print("judge true pairs",pos,"\njudge same-topic",topic,"\njudge mismatched principle",wrong,"sec/call",round((time.time()-t0)/36,2))
neg=topic+wrong
print("AUC",round(sum((p>n)+0.5*(p==n) for p in pos for n in neg)/(len(pos)*len(neg)),3))
