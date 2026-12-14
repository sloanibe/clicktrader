// Build a separate price-path proxy, never a substitute for a native MultiCharts export.
// node tools/mes_ask_ranges.cjs <MESU26 ask CSV> <output stem>
// Input: Date,Time,Price,Volume (Pacific, second resolution, .25 tick).
const fs = require('node:fs');
const [file,stem] = process.argv.slice(2);
if (!stem) throw Error('Pass ask CSV path and output stem');
function series(n) {
  let o,h,l,rows=['BarNumber,Time,Open,High,Low,Close'], last;
  return {
    update(t,p,reset) {
      if (reset || o===undefined) o=h=l=p;
      // First quote outside the range completes the previous bar. Fill through gaps.
      while (p>l+n || p<h-n) {
        const up=p>l+n, c=up?l+n:h-n;
        rows.push([rows.length,t,o/4,(up?c:h)/4,(up?l:c)/4,c/4].join(','));
        o=h=l=c+(up?1:-1);
      }
      h=Math.max(h,p);l=Math.min(l,p);last=t;
    },
    save() {fs.writeFileSync(stem+n+'.csv',rows.join('\n')+'\n');console.log(n,rows.length-1,last)}
  };
}
const series4=series(4),series7=series(7);
let prev='',day='',lastTime='',session,prior,lines=0;
function tick(line){
  if(!line || line[0]==='"') return;
  const i=line.indexOf(','), d=line.slice(0,i),clock=line.slice(i+1,i+9);
  if (d!==prev) {
    const [m,a,y]=d.split('/');day=y+'-'+m.padStart(2,'0')+'-'+a.padStart(2,'0');prev=d;
  }
  const t=day+' '+clock;
  if(t<lastTime)throw Error('time reversal at '+t);
  lastTime=t;lines++;
  const p=Number(line.slice(i+10,line.indexOf(',',i+10)))*4;
  if(!Number.isInteger(p))throw Error('off grid '+line);
  const key=clock>='15:00:00'?day:clock<'14:00:00'?null:session;
  const reset=key!==null && key!==session;
  if(key!==null)session=key;
  if (prior===p&&!reset) return;
  series4.update(t,p,reset);series7.update(t,p,reset);prior=p;
}
(async()=>{
 let tail='';
 for await(const chunk of fs.createReadStream(file,{encoding:'utf8',highWaterMark:1024*1024})){
   const rows=(tail+chunk).split('\n');tail=rows.pop();
   for(const row of rows) tick(row);
 }
 tick(tail);series4.save();series7.save();console.log('quotes',lines);
})();
