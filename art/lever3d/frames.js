const {chromium}=require('playwright');const fs=require('fs');
(async()=>{const b=await chromium.launch({args:['--use-gl=angle','--use-angle=swiftshader','--allow-file-access-from-files']});
const p=await b.newPage();p.on('pageerror',e=>console.log('ERR',e.message));
await p.goto('file://'+process.cwd()+'/frames.html');await p.waitForFunction(()=>window.ready,null,{timeout:180000});
console.log(await p.evaluate(()=>window.counts));
fs.mkdirSync('out',{recursive:true});
const n=+process.argv[2]||9, max=+process.argv[3]||100;
for(let i=0;i<n;i++){const deg=max*i/(n-1);const d=await p.evaluate(a=>window.shot(a),deg);fs.writeFileSync(`out/lever_${String(i).padStart(2,'0')}.png`,Buffer.from(d.split(',')[1],'base64'));}
await b.close();})();
