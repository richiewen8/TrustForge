// Exercise the actual shared controller with a simulated portal origin and API.
const vm=require('node:vm'),fs=require('node:fs'),assert=require('node:assert/strict');
const dom={},memory=new Map(),calls=[];
const get=id=>dom[id]??={dataset:{},hidden:true,close(){},replaceChildren(){this.innerHTML=''},addEventListener(){},setAttribute(k,v){this[k]=v},getAttribute(k){return this[k]},querySelector(){return null},classList:{toggle(){},remove(){},contains(){return false}}};
const storage={getItem:k=>memory.get(k)||null,setItem:(k,v)=>memory.set(k,v),removeItem:k=>memory.delete(k)};
const config={zone:'lan.test',ca:'ca.lan.test',issuer:'https://id.lan.test/realms/trustforge-dev'};
let grants=[],restore=true,mailbox=null,mailAdminDomain=null;
const ctx=vm.createContext({TextEncoder,
 matchMedia:()=>({matches:true}),document:{querySelector:get,documentElement:{}},window:{addEventListener(){},scrollTo(){}},
 location:{origin:'https://portal.lan.test',protocol:'https:',hash:''},
 navigator:{language:'zh-CN'},history:{replaceState(){}},localStorage:storage,sessionStorage:storage,
 crypto:require('node:crypto').webcrypto,URLSearchParams,clearTimeout,setTimeout,fetch:async(path,options)=>{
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
  if(path==='/api/v1/workspace')return ok({name:'<venti>',roles:grants,mailbox,mailAdminDomain});
  if(path==='/api/v1/admin/permissions'||path==='/api/v1/permission-audit')return ok({me:'a',bootstrap:false,pending:[],members:[],audit:[]});
  if(path.startsWith('/api/v1/admin/users?'))return ok({rows:[{id:'c',username:'staff',enabled:true,roles:[]}],teams:[]});
  if(path==='/api/v1/application-console')return ok({roles:grants,inventory:{services:[],certificates:[],jobs:[]}});
  if(path==='/api/v1/console')return ok({roles:grants,inventory:{services:[],certificates:[],jobs:[]}});
  if(path==='/api/v1/admin/mail-security')return ok({report:{domain:'corp.test',checks:[{name:'DKIM <selector>',status:'error',detail:'invalid'}]}});
  if(path==='/api/v1/admin/ca-lifecycle')return ok({available:true,state:{alerts:[]},devices:[{name:'pc',network:{os:'windows',mode:'native',vpn:'huawei-native'},heartbeat:1}]});
  if(path.startsWith('/api/v1/admin/mailboxes?'))return ok({enabled:true,domain:'corp.test',automatic:true,quotaMiB:5120,rows:[{employee:{id:'123',username:'<staff>',authorized:true},address:'staff@corp.test',linked:true,state:'linked',used:0,limit:1048576}]});
  if(path==='/api/v1/admin/mail')return ok({enabled:false,port:465,host:'mail.test',hasPassword:true,username:'sender',sender:'sender@corp.test',recipients:'admin@corp.test'});
  if(path==='/api/v1/admin/mail-delegations')return ok({me:'a',entries:[{id:'a'},{id:'b',pending:{action:'request',actor:'b',operator:'operator',username:'operator',at:1000}}],audit:[]});
  if(path==='/api/v1/admin/mailboxes/123/signature'){
   if(options.method==='PUT'){
    assert.deepEqual(JSON.parse(options.body),{email:'staff@corp.test',mailboxId:123,approved:true,profile:{name:'Staff',phone:'',department:'Ops',title:''}});
    return {ok:true,status:204};
   }
   return ok({approved:true,profile:{name:'<Staff>',phone:'123',department:'Ops',title:''}});
  }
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
 mailbox='access';await run('load()');
 assert.match(get('#content').innerHTML,/开通邮箱权限/);
 assert.doesNotMatch(get('#content').innerHTML,/https:\/\/mail[.]lan/);
 grants=['PlatformAdmin','SuperAdmin','Inheritance','MailboxAdmin'];
 mailAdminDomain='corp.test';await run('load()');
 assert.match(get('#content').innerHTML,/https:\/\/mail\.corp\.test\/admin\//);
 assert.doesNotMatch(get('#content').innerHTML,/请联系管理员|\/account\//);
 grants.push('tf-access-stalwart');mailbox='open';await run('load()');
 assert.match(get('#content').innerHTML,/mail\.lan\.test\/account\//);
 assert.match(get('#content').innerHTML,/mail\.corp\.test\/admin\//);
 mailAdminDomain=null;mailbox='access';await run('load()');
 assert.doesNotMatch(get('#content').innerHTML,/请联系管理员|\/admin\//);
 assert.match(get('#content').innerHTML,/data-id="mailboxes"/);
 grants=['tf-access-nextcloud','tf-access-stalwart','tf-access-technitium'];
 mailbox='frozen';await run('load()');
 assert.match(get('#content').innerHTML,/邮箱已冻结/);
 assert.doesNotMatch(get('#content').innerHTML,/https:\/\/mail[.]lan/);
 mailbox='open';
 await run('load()');
 const html=get('#content').innerHTML;
 for(const host of ['nextcloud','mail','dns'])assert.ok(html.includes('https://'+host+'.lan.test/'));
 assert.ok(!html.includes('https://api.'));
 await run("act('go','profile')");
 assert.match(get('#content').innerHTML,/修改密码/);
 await run("act('go','profile')");
 assert.equal((get('#page-tabs').innerHTML.match(/data-action="closePage"/g)||[]).length,1);
 await run("act('closePage','profile')");
 assert.equal(run('page'),'desk');
 await run("act('closePage','desk')");
 assert.equal(run('openPages.length'),1);
 get('#lang').onclick();
 assert.equal(get('#profile').textContent,'My account');
 grants=['MailboxAdmin','ApplicationAdmin'];await run("act('go','mailboxes')");
 assert.match(get('#content').innerHTML,/mb-quota/);
 assert.doesNotMatch(get('#content').innerHTML,/data-action="signature"|delegate-request/);
 assert.doesNotMatch(get('nav').innerHTML,/data-id="(users|dns|permissions)"/);
 for(const mailProtection of ['super','elevated'])for(const mailbox of ['off','lost'])
  assert.doesNotMatch(run("mailboxCell("+JSON.stringify({enabled:true,id:'x',mailProtection,mailbox})+")"),/repairMailbox/);
 assert.equal(run(`(()=>{const saved=model,original=services;try{
   model={inventory:{archives:[{id:'old',retired:true},{id:'parked',retired:false}]}};
   services=[{id:'old'},{id:'live'},{id:'parked'}];
   const visible=certificateServices().map(s=>s.id).join(',');
   showRetiredCertificates=true;
   return visible+':'+certificateServices().length;
 }finally{model=saved;services=original;showRetiredCertificates=false}})()`),'live,parked:3');
 assert.match(run("mailboxCell({enabled:true,id:'x',mailbox:'lost'})"),/repairMailbox/);
 assert.doesNotMatch(run("mailboxCell({enabled:true,id:'x',mailbox:'frozen'})"),/repairMailbox/);
 grants=['SuperAdmin','PlatformAdmin'];await run("act('go','permissions')");
 const inheritedMail=run("delegationPanel({domain:'corp.test',delegations:{me:'x',entries:[{id:'x',grant:{username:'owner'},inherited:true}],audit:[]}})");
 assert.match(inheritedMail,/https:\/\/mail\.corp\.test\/admin\//);
 assert.doesNotMatch(inheritedMail,/delegate-request/);
 const revokedMail=run("delegationPanel({domain:'corp.test',delegations:{me:'x',entries:[{id:'x',revoked:true}],audit:[]}})");
 assert.doesNotMatch(revokedMail,/https:\/\/mail\.corp\.test\/admin\//);
 assert.match(revokedMail,/delegate-request/);
 assert.match(get('nav').innerHTML,/aria-controls="group-users" aria-expanded="false"/);
 await run("act('fold','users')");
 await run("act('go','permissions')");
 assert.match(get('nav').innerHTML,/aria-controls="group-users" aria-expanded="true"/);
 assert.match(get('#content').innerHTML,/resetEmployee/);
 grants=['PlatformAdmin'];await run("act('go','permissions')");
 assert.match(get('#content').innerHTML,/resetEmployee/);
 grants=['Auditor'];await run("act('go','permissions')");
 assert.doesNotMatch(get('#content').innerHTML,/resetEmployee|permissionEdit/);
 grants=['Auditor'];await run("act('go','alerts')");
 assert.equal(run('page'),'alerts');
 assert.doesNotMatch(get('nav').innerHTML,/data-id="(users|mailboxes|mailsecurity|dns|endpoints|databases|recovery)"/);
 grants=['PlatformAdmin'];await run("act('go','desk')");
 for(const id of ['users','mailboxes','dns','endpoints','databases','recovery'])assert.ok(get('nav').innerHTML.includes('data-id="'+id+'"'));
 await run("act('go','alerts')");
 assert.match(get('#actions').innerHTML,/smtpTest/);
 assert.match(get('#content').innerHTML,/DKIM &lt;selector&gt;/);
 await run("act('go','mailsecurity')");
 assert.match(get('#actions').innerHTML,/scanMailSecurity/);
 await run("act('go','mailboxes')");
 assert.match(get('#content').innerHTML,/mb-freeze/);
 assert.match(get('#content').innerHTML,/delegate-request/);
 assert.match(get('#content').innerHTML,/delegate-approve/);
 assert.match(get('#content').innerHTML,/admin@corp.test/);
 assert.doesNotMatch(get('#content').innerHTML,/https:\/\/mail.corp.test\/admin\//);
 assert.match(get('#content').innerHTML,/mb-quota/);
 assert.match(get('#content').innerHTML,/&lt;staff&gt;/);
 assert.match(get('#content').innerHTML,/Auto-provision/);
 assert.match(get('#content').innerHTML,/data-action="signature"/);
 await run("mailboxes.rows[0].accountId=123;modal=(t,h,s,fn)=>{globalThis.html=h;globalThis.submit=fn};act('signature','123')");
 assert.match(ctx.html,/&lt;Staff&gt;/);
 assert.match(ctx.html,/name="approved" required/);
 const fields={name:'Staff',phone:'',department:'Ops',title:''};
 await assert.rejects(ctx.submit(fields),/256/);
 await assert.rejects(ctx.submit({...fields,approved:'on',title:'王'.repeat(86)}),/256/);
 await ctx.submit({...fields,approved:'on'});
 await run("act('go','alerts')");
 await run("modal=(title,html)=>globalThis.mailForm=html;act('smtp')");
 assert.match(ctx.mailForm,/admin@corp.test/);
 assert.match(ctx.mailForm,/name="password" type="password" value=""/);
 await run("act('go','endpoints')");
 assert.match(get('#content').innerHTML,/Huawei firewall VPN/);
 assert.match(get('#content').innerHTML,/Run diagnostics/);
 await run("act('go','cert')");
 run("services=[{id:'one',name:'Mailnora',sans:['mail.lan.test'],enabled:true,renewalEnabled:true}];certs=[{serviceId:'one',jobId:'job',certificateNotAfter:'2099-07-01'}];render()");
 for(const key of ['#role','#title','#subtitle','#actions','#content'])assert.doesNotMatch(get(key).innerHTML||get(key).textContent,/[一-龥]/);
 for(const text of ['All certificates','Valid','Reissue','Revoke','Download','Details','Service / domain'])assert.ok(get('#content').innerHTML.includes(text),text);
 for(const action of ['details','download','issue','revoke']){
   await run("modal=(title,html,label)=>globalThis.formText=title+html+label;act('"+action+"','one')");
   assert.doesNotMatch(ctx.formText,/[一-龥]/);
 }
 run("services[0].name='中文服务';render()");
 assert.match(get('#content').innerHTML,/中文服务/);
 get('#lang').onclick();
 await run("act('go','cert')");
 assert.match(get('#content').innerHTML,/全部证书/);
 assert.equal(get('#role').textContent,'平台管理员');
 grants=[];await run("act('go','recovery')");
 assert.equal(run('page'),'desk');
 assert.doesNotMatch(get('#page-tabs').innerHTML,/endpoints|alerts/);
 assert.ok(![...memory.values()].includes('fixture'));
 restore=false;run('reset()');await run('start()');assert.equal(get('#login').hidden,false);
 console.log('Workspace routing, app grants, language, access downgrade and restore OK');
})().catch(err=>{console.error(err);process.exitCode=1});
