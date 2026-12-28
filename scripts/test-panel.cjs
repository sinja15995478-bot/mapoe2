const fs=require('fs'),vm=require('vm'),assert=require('assert/strict');
const read=f=>fs.readFileSync(__dirname+'/../web/'+f,'utf8');
const html=read('index.html'), source=read('app.js'), nodes={};
function id(k){
  assert(html.includes('id="'+k+'"'),k);
  return nodes[k]??={value:k==='stashCatFilter'?'all':'',replaceChildren(){this.innerHTML=''}};
}
const state={manifest:require('../data/manifest.json'),currencies:require('../data/currencies.json'),stashPricesCatalog:require('../data/stash_prices.json'),demoStashData:require('../data/demo_stash.json'),stashWebFallback:true};
state.selectedStashTabs=new Set(state.demoStashData.tabs.map(t=>t.id));
const storage=()=>{const m=new Map();return {getItem:k=>m.get(k),setItem:(k,v)=>m.set(k,v)}};
const ctx=vm.createContext({state,document:{getElementById:id},escapeHtml:String,localStorage:storage(),sessionStorage:storage()});
vm.runInContext(read('farm-session.js')+'\n'+source.slice(source.indexOf('function evaluateStashClientFallback'),source.indexOf('// WAYSTONE TAB')),ctx);
(async()=>{
  assert(await ctx.evaluateStash());assert.equal(id('stashDivPerHour').textContent,'측정 대기');
  await ctx.farmAction('start');assert.match(id('farmClock').textContent,/측정 중/);
  state.stashCustomJson='[{"typeLine":"Divine Orb","stackSize":3}]';
  assert(await ctx.evaluateStash());assert.equal(id('stashTotalDiv').textContent,'3.00 Div');assert.match(id('farmClock').textContent,/측정 전/);
  assert(id('btnStashFarmSim').hidden);
  await ctx.farmAction('start');await ctx.farmAction('pause');await ctx.farmAction('pause');await ctx.farmAction('end');
  assert.match(id('farmClock').textContent,/종료/);
  state.stashCustomJson='{';assert.equal(await ctx.evaluateStash(),false);
  assert.equal(id('stashTotalDiv').textContent,'—');assert.equal(state.stashEval,null);
  console.log('PASS panel rendering and actions');
})().catch(e=>{console.error(e);process.exitCode=1})
