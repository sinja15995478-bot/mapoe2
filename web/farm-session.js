'use strict';
// Store only valuation points. Clipboard contents and account authorization stay outside the journal.
function farmSession(storage, key, op, value, now = Date.now()) {
  const name = 'exilepulse.farm.v2.' + key;
  let session = JSON.parse(storage.getItem(name) || 'null');
  if (op === 'start') session = {start:now, paused:0, pauseAt:null, end:null, points:[]};
  if (!session) return {points:[], status:'idle', elapsed:0, rate:null, delta:null};
  const active = session.end === null && session.pauseAt === null;
  if (op === 'resume' && session.pauseAt !== null && session.end === null) {
    session.paused += now - session.pauseAt;
    session.pauseAt = null;
  }
  const elapsed = Math.max(0,(session.end ?? session.pauseAt ?? now) - session.start - session.paused);
  if (active && ['start','save','pause','end'].includes(op)) {
    if (!value || !Number.isFinite(value.totalEx) || !(value.divineRate > 0)) throw Error('평가 금액 또는 환율을 확인하세요.');
    session.points.push({timeLabel:new Date(now).toTimeString().slice(0,8),timestampMs:now,
      elapsed,totalEx:value.totalEx,totalDiv:value.totalDiv,rate:value.divineRate});
    if (session.points.length>240) session.points.splice(1,1);
    if(op==='end') session.end=now;
    if(op==='pause') session.pauseAt=now;
  }
  if (op==='end' && session.pauseAt!==null) session.end=session.pauseAt;
  if(op!=='read') storage.setItem(name,JSON.stringify(session));
  const first=session.points[0], last=session.points[session.points.length-1];
  const delta=session.points.length>1?last.totalEx-first.totalEx:null;
  return {points:session.points,elapsed,delta,
    status:session.end!==null?'done':session.pauseAt!==null?'paused':'running',
    rate:delta!==null && last.elapsed>=60000 ? delta/last.rate*3600000/last.elapsed : null};
}

function parseStashInput(raw) {
  let parsed;
  try {parsed=JSON.parse(raw)} catch {throw Error('JSON 문법을 확인하세요.')}
  const items=Array.isArray(parsed)?parsed:parsed?.stash?.items??parsed?.items;
  if(!Array.isArray(items) || items.some(x=>!x || ![x.name,x.nameKo,x.typeLine,x.baseType].some(s=>typeof s==='string'&&s.trim())
    || (x.stackSize!=null && (!Number.isSafeInteger(Number(x.stackSize)) || Number(x.stackSize)<1))))
    throw Error('아이템 이름과 수량이 있는 items 배열을 확인하세요.');
  return items;
}

async function loadSelectedTabs(tabs, selected, fetchOne, progress, wait=ms=>new Promise(r=>setTimeout(r,ms))) {
  const wanted=tabs.filter(t=>selected.has(t.id));
  if(!wanted.length || wanted.length!==selected.size) throw Error('창고 탭을 다시 선택하세요.');
  const loaded=[];
  for(const tab of wanted){
    progress(loaded.length+1,wanted.length);
    const response=await fetchOne(tab);
    if(!response.ok) throw Error(tab.name+' 조회 실패 ('+response.status+') · 잠시 후 새로고침하세요.');
    const data=await response.json();
    if(!Array.isArray(data?.stash?.items)) throw Error(tab.name+' 아이템 목록이 누락됐습니다.');
    loaded.push({...tab,items:data.stash.items});
    if(loaded.length<wanted.length) await wait(300);
  }
  return loaded;
}
