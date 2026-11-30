# G4 side check: how far do book sources that need NO key get with Korean non-fiction titles? (no personal data is sent: titles only)
import json, urllib.request, urllib.parse, time, sys
sys.stdout.reconfigure(encoding="utf-8")
B=["사피엔스","총 균 쇠","생각에 관한 생각","이기적 유전자","코스모스","정의란 무엇인가","넛지","팩트풀니스","안티프래질","블랙 스완","아주 작은 습관의 힘","몰입","그릿","클루지","설득의 심리학","국가란 무엇인가","역사의 쓸모","나의 문화유산답사기","열하일기","목민심서","시골의사의 아름다운 동행","강의 나의 동양고전 독법","거의 모든 것의 역사","과학혁명의 구조","군주론","국부론","자유론","침묵의 봄","지리의 힘","떨림과 울림"]
def get(u):
    r=urllib.request.Request(u,headers={"User-Agent":"book-lookup-test/0.1"}); return json.load(urllib.request.urlopen(r,timeout=20))
def google(t):
    d=get("https://www.googleapis.com/books/v1/volumes?"+urllib.parse.urlencode({"q":"intitle:"+t,"langRestrict":"ko","maxResults":5})); 
    return any(t.replace(" ","") in (i["volumeInfo"].get("title","")).replace(" ","") and i["volumeInfo"].get("industryIdentifiers") for i in d.get("items",[]))
def openlib(t):
    d=get("https://openlibrary.org/search.json?"+urllib.parse.urlencode({"title":t,"limit":5,"fields":"title,isbn"}))
    return any(t.replace(" ","") in x.get("title","").replace(" ","") and x.get("isbn") for x in d.get("docs",[]))
for name,f in (("google",google),("openlibrary",openlib)):
    ok=err=0; first=None
    for t in B:
        try: ok+=bool(f(t))
        except Exception as e:
            err+=1; first=first or repr(e)[:120]
            if err>=3 and ok==0: break
        time.sleep(1.1)
    print(name,"found with ISBN",ok,"/",len(B),"errors",err,first or "",flush=True)
