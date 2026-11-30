import json, time, urllib.request, math, sys
sys.stdout.reconfigure(encoding="utf-8")
def post(p, b, t=300):
    r = urllib.request.Request("http://127.0.0.1:11434"+p, json.dumps(b).encode(), {"Content-Type":"application/json"})
    return json.load(urllib.request.urlopen(r, timeout=t))
# 12 structural pairs (a,b): same mechanism, different domain. Synthetic notes, not quotations.
PAIRS=[
("항생제를 자주 쓰면 살아남은 내성균만 번식해 결국 약이 듣지 않게 된다.","시험 점수로 교사를 평가하자 점수만 올리는 수업이 살아남아 점수는 더 이상 실력을 말해주지 않게 되었다."),
("산불을 모조리 막은 숲에는 마른 덤불이 쌓여 한번 불이 나면 걷잡을 수 없이 번진다.","작은 경기침체를 매번 구제한 금융시장은 부실이 누적되어 훗날 더 큰 위기를 맞는다."),
("면역계는 자기 세포와 침입자를 구별하지 못하면 자기 몸을 공격한다.","규정 준수를 감시하는 조직이 선의의 실수와 부정을 구별하지 못하면 성실한 직원부터 떠난다."),
("도시의 도로를 넓히면 차가 더 몰려 정체가 다시 시작된다.","업무를 빨리 처리하는 도구를 도입하자 요청이 더 늘어 야근 시간은 그대로였다."),
("근육은 미세하게 찢어진 뒤 회복되는 과정에서 더 강해진다.","작은 실패를 겪고 복기한 조직은 다음 충격에 더 단단해진다."),
("개미는 각자 단순한 규칙만 따르지만 군집 전체는 최단 경로를 찾아낸다.","시장 참여자는 각자 자기 이익만 따지지만 가격은 흩어진 정보를 모아 자원을 배분한다."),
("악보의 쉼표는 소리가 없는 자리지만 그 덕분에 선율이 들린다.","동양화의 여백은 그리지 않은 자리지만 그 덕분에 형상이 살아난다."),
("빙하가 녹으면 햇빛을 반사하던 면이 줄어 온도가 더 오르고 빙하가 더 빨리 녹는다.","뱅크런 소문이 돌면 인출이 늘고 잔고가 줄어 소문이 더 그럴듯해진다."),
("유전적 다양성이 낮은 바나나 농장은 병 하나에 전멸할 수 있다.","비슷한 경력의 사람만 모인 이사회는 같은 맹점을 공유해 한 번의 오판에 무너진다."),
("언어를 배우는 아이는 틀린 문장을 먼저 내뱉고 어른의 반응을 보며 고쳐간다.","스타트업은 부족한 시제품을 먼저 내놓고 고객의 반응을 보며 고쳐간다."),
("나침반은 길을 알려주지 않지만 방향을 잃지 않게 한다.","헌법은 개별 사건의 답을 주지 않지만 판결이 원칙에서 벗어나지 않게 한다."),
("수도승은 소유를 줄여 마음의 자유를 얻었다.","시인은 정형률이라는 제약 안에서 오히려 표현의 자유를 얻었다."),
]
notes=[]; 
for i,(a,b) in enumerate(PAIRS): notes+= [(i,a),(i,b)]
# same-topic distractors: lexically close to one side, different mechanism
D=["항생제는 세균의 세포벽 합성을 막아 감염을 치료한다.","교사 평가는 학교마다 방식이 다르다.","숲은 탄소를 흡수하고 생물의 서식처가 된다.","금융시장은 자금의 수요자와 공급자를 이어준다.","면역계는 선천면역과 적응면역으로 나뉜다.","회사의 감사 조직은 매년 정기 점검을 한다.","도시의 도로는 보행자와 차가 함께 쓰는 공공재다.","새 업무 도구를 쓰려면 교육이 필요하다.","근육은 단백질로 이루어져 있다.","조직 문화는 리더의 행동에서 만들어진다.","개미는 페로몬으로 의사소통한다.","시장 가격은 매일 변한다.","악보는 음의 높이와 길이를 기록한다.","동양화는 먹과 붓을 주로 사용한다.","빙하는 눈이 오랜 세월 쌓여 만들어진다.","은행은 예금을 받아 대출한다.","바나나는 열대 지방에서 재배된다.","이사회는 회사의 주요 의사결정을 한다.","아이는 생후 일 년 무렵 첫 단어를 말한다.","스타트업은 초기에 투자를 유치한다.","나침반은 지구 자기장을 이용한다.","헌법은 국가의 최고 법규범이다.","수도승은 수도원에서 공동생활을 한다.","시인은 운율과 심상으로 감정을 표현한다."]
for d in D: notes.append((-1,d))
T=[n[1] for n in notes]
def emb(x):
    t=time.time(); r=post("/api/embed",{"model":"bge-m3","input":x}); return r["embeddings"], time.time()-t
def cos(a,b): return sum(x*y for x,y in zip(a,b))/math.sqrt(sum(x*x for x in a)*sum(y*y for y in b))
def rank(E,name):
    R=[]
    for i in range(24):
        j=i^1
        s=sorted([k for k in range(len(E)) if k!=i], key=lambda k:-cos(E[i],E[k]))
        R.append(s.index(j)+1)
    print(f"{name}: hit@1={sum(r<=1 for r in R)}/24 hit@3={sum(r<=3 for r in R)}/24 hit@5={sum(r<=5 for r in R)}/24 MRR={sum(1/r for r in R)/24:.3f} ranks={R}",flush=True)
    return R
emb(["준비"]); E,t=emb(T); print("embed raw",len(T),"notes",round(t,2),"s",flush=True); rank(E,"A raw")
SYS="너는 메모에서 분야와 무관한 작동 원리를 뽑는다. 원문에 나온 사물·직업·분야 이름을 쓰지 말고, '무엇이 어떻게 되면 어떤 결과가 생긴다'는 추상적 인과 구조를 한국어 한 문장으로 쓴다."
P=[];lat=[];leak=0
for x in T:
    t=time.time()
    r=post("/api/chat",{"model":"gemma4:e2b","stream":False,"think":False,"options":{"temperature":0,"num_predict":120},"messages":[{"role":"system","content":SYS},{"role":"user","content":x}],"format":{"type":"object","properties":{"principle":{"type":"string"}},"required":["principle"]}})
    lat.append(time.time()-t)
    try: p=json.loads(r["message"]["content"])["principle"]
    except Exception: p=x; leak+=1
    P.append(p)
print("gen latency avg",round(sum(lat[1:])/len(lat[1:]),2),"max",round(max(lat),2),"first",round(lat[0],2),"parse_fail",leak)
EP,_=emb(P); rank(EP,"B gemma principle")
rank([[x+y for x,y in zip(a,b)] for a,b in zip(E,EP)],"C raw+principle")
json.dump(list(zip(T,P)),open(sys.argv[1],"w",encoding="utf-8"),ensure_ascii=False,indent=1)
for i in range(24): print(notes[i][0],"|",P[i])
