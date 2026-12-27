from pathlib import Path
import json,sys,os,time
from html import escape
def dashboard(title,groups,demo=False,performance=None):
 def num(n):return f'{n:,}'
 def bar(n,m):
  return f'<div class="track"><div style="width:{n*100/m:.3f}%"></div></div>'
 total=sum(sum(t for _,n,t in row['recipes']) for row in groups)
 done=sum(sum(n for _,n,t in row['recipes']) for row in groups)
 tag='Illustrative snapshot' if demo else 'Complete' if done==total else 'Running'
 html="""<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Crafting simulations | Progress</title>
<style>*{box-sizing:border-box}body{background:#f2f6f7;color:#152c3b;font:15px/1.4 'Segoe UI',sans-serif;font-variant-numeric:tabular-nums;margin:0}main{max-width:950px;margin:auto;padding:20px}article,header{background:white;border:1px solid #dfe6ea;border-radius:16px;padding:20px 24px}header{background:#102e3b;color:white;--tone:#78dfb7;margin-bottom:14px}h1{font-size:clamp(23px,4vw,32px);margin:7px 0 12px}h2{font-size:19px;margin:0}section{display:flex;justify-content:space-between;font-weight:600;align-items:center;gap:12px}small,footer{font-size:13px;color:#536a77}header small{color:#c3dadf}header span{color:#86e2c4;font-size:12px;font-weight:700;letter-spacing:1.6px}header b{font-size:28px}b{color:var(--tone);font-size:22px}.track{background:#e2ebef;height:10px;border-radius:15px;overflow:hidden;margin:6px 0}.track div{background:var(--tone);height:100%;border-radius:15px}header .track{height:13px;background:#34535f}article{--tone:#08785d}article.blue{--tone:#3767b7}aside{background:#ebf1f5;color:#465c6d;border-radius:6px;padding:4px 8px;font-size:12px}header aside{background:#2c4958;color:#cef3e5}summary{cursor:pointer;color:#546d7c;font-size:13px;margin:10px 0}details section{font-size:13px;margin:5px 0;display:grid;grid-template-columns:minmax(0,2fr) 1fr 56px}details .track{height:6px}details small{text-align:right}footer{text-align:center;margin:14px 0}#grid{display:grid;grid-template-columns:1fr 1fr;gap:14px}@media(max-width:670px){#grid{grid-template-columns:1fr}main{padding:10px}article,header{padding:16px}}</style><main><header><section><span>CRAFTING SIMULATIONS</span><aside>"""+tag+'</aside></section><h1>'+escape(title)+'</h1><section>Overall progress<b>'+f'{100*done/total:.1f}%</b></section>'+bar(done,total)+f'<small>{num(done)} / {num(total)} attempts</small></header><div id="grid">'
 if performance:
  p=performance
  hit=p['hits']/max(1,p['hits']+p['misses'])
  def duration(t):
   return f"{int(t)//3600}h {int(t)//60%60}m {int(t)%60}s"
  summary=(f"{p['rate']:,.1f} crafts/s &middot; Wall {duration(p['wall'])} &middot; CPU {duration(p['cpu'])} &middot; "
           f"Estimated remaining {duration(p['eta'])}<br>Cache hits {hit:.1%} &middot; {p['hits']:,} calculations avoided "
           f"&middot; {p['waits']:,} shared waits &middot; Managed heap {p['heap']:,.1f} MiB")
  html=html.replace('</header>', '<br><small>'+summary+'</small></header>')
 for g in groups:
  n=sum(x[1] for x in g['recipes']);m=sum(x[2] for x in g['recipes'])
  assert all(0<=a<=b and b>0 for _,a,b in g['recipes'])
  cls="blue" if "Artisan" in g["solver"] else ""
  html+=f'<article class="{cls}"><section><h2>{escape(g["solver"])}</h2><aside>{escape(g["profile"])}</aside></section><section><small>{num(n)} / {num(m)}</small><b>{100*n/m:.1f}%</b></section>'+bar(n,m)+'<details open><summary>By recipe</summary>'
  for label,a,b in g['recipes']:
   html+='<section>'+escape(label)+bar(a,b)+'<small>'+num(a)+'</small></section>'
  html+='</details></article>'
 html+='</div><footer>'+('Demo counts only · 20,000 attempts per recipe in each group' if demo else time.strftime('%H:%M:%S')+(' · All runs complete' if done==total else ' · Updates every 3 seconds<script>setTimeout(()=>location.reload(),3000)</script>'))+'</footer></main>'
 return html,done==total
