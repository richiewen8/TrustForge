// Exercise the actual shared controller with a simulated portal origin and API.
const vm=require('node:vm'),fs=require('node:fs'),assert=require('node:assert/strict');
const dom={},memory=new Map(),calls=[];
const get=id=>dom[id]??={dataset:{},hidden:true,close(){},replaceChildren(){this.innerHTML=''},classList:{remove(){}}};
const storage={getItem:k=>memory.get(k)||null,setItem:(k,v)=>memory.set(k,v),removeItem:k=>memory.delete(k)};
const config={zone:'lan.test',ca:'ca.lan.test',issuer:'https://id.lan.test/realms/trustforge-dev'};
let grants=[],restore=true;
const ctx=vm.createContext({
 document:{querySelector:get,documentElement:{}},window:{addEventListener(){},scrollTo(){}},
 location:{origin:'https://portal.lan.test',protocol:'https:',hash:''},
 navigator:{language:'zh-CN'},history:{replaceState(){}},localStorage:storage,sessionStorage:storage,
 URLSearchParams,clearTimeout,setTimeout,fetch:async(path,options)=>{
  calls.push(path);
  const ok=value=>({ok:true,status:200,json:async()=>value});
  if(path==='/config.json')return ok(config);
  if(path==='/api/v1/session/browser'){
   const b=JSON.parse(options.body);
   assert.equal(b.portal,true);
   assert.equal(options.headers['X-TrustForge-Console'],'1');
   return restore?ok({access:'fixture',generation:'one',seconds:300}):{status:204};
  }
  assert.equal(options.headers.Authorization,'Bearer fixture');
  if(path==='/api/v1/workspace')return ok({name:'<venti>',roles:grants});
  if(path==='/api/v1/console')return ok({roles:grants,inventory:{services:[],certificates:[],jobs:[]}});
  if(path==='/api/v1/admin/ca-lifecycle')return ok({available:true,state:{},devices:[{name:'pc',network:{os:'windows',mode:'native',vpn:'huawei-native'},heartbeat:1}]});
  if(path.includes('certificate-alerts'))return ok([]);
  throw Error('Unexpected request '+path);
 }
});
ctx.window=Object.assign(ctx,ctx.window);
const run=s=>vm.runInContext(s,ctx);
run(fs.readFileSync('deploy/bare-metal/portal/portal.js','utf8'));
run(fs.readFileSync('TrustForge.Api/Console/console.js','utf8').replace('\nstart();','\n'));
(async()=>{
 storage.setItem('trustforge.page','users');
 await run('start()');
 assert.equal(run('page'),'desk');
 assert.match(get('#content').innerHTML,/&lt;venti&gt;/);
 assert.doesNotMatch(get('nav').innerHTML,/运维|DNS|证书|审计/);
 assert.ok(!calls.includes('/api/v1/console'));
 assert.match(get('#content').innerHTML,/data-action="employeeSetup"/);
 grants=['tf-access-nextcloud','tf-access-stalwart','tf-access-technitium'];
 await run('load()');
 const html=get('#content').innerHTML;
 for(const host of ['nextcloud','mail','dns'])assert.ok(html.includes('https://'+host+'.lan.test/'));
 assert.ok(!html.includes('https://api.'));
 await run("act('go','profile')");
 assert.match(get('#content').innerHTML,/修改密码/);
 get('#lang').onclick();
 assert.equal(get('#profile').textContent,'My account');
 grants=['Auditor'];await run("act('go','alerts')");
 assert.equal(run('page'),'alerts');
 assert.doesNotMatch(get('nav').innerHTML,/data-id="(users|dns|endpoints|recovery)"/);
 grants=['PlatformAdmin'];await run("act('go','desk')");
 for(const id of ['users','dns','endpoints','recovery'])assert.ok(get('nav').innerHTML.includes('data-id="'+id+'"'));
 await run("act('go','endpoints')");
 assert.match(get('#content').innerHTML,/华为防火墙 VPN/);
 assert.match(get('#content').innerHTML,/一键诊断/);
 grants=[];await run("act('go','recovery')");
 assert.equal(run('page'),'desk');
 assert.ok(![...memory.values()].includes('fixture'));
 restore=false;run('reset()');await run('start()');assert.equal(get('#login').hidden,false);
 console.log('Workspace routing, app grants, language, access downgrade and restore OK');
})().catch(err=>{console.error(err);process.exitCode=1});
