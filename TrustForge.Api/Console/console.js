'use strict';
const $ = s => document.querySelector(s);
const esc = x => String(x ?? '').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const roles={PlatformAdmin:'平台管理员',CertificateOperator:'证书操作员',Auditor:'审计员'};
const pages={
 home:['工作台','查看证书有效期与最近的签发任务','M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z'],
 cert:['证书管理','申请和部署证书，下载公开证书或完整证书链','M5 20H3V3h18v17h-2M7 7h10M8 11h8M9 16a3 3 0 1 0 6 0 3 3 0 1 0-6 0M10 19v4l2-1 2 1v-4'],
 ca:['CA 管理中心','检查内网签发服务、证书链和下载门户','M12 2L3 6v6q0 6 9 10 9-4 9-10V6zM8 12l3 3 5-6'],
 health:['证书健康检查','核对在线证书、自动续期、失败重试与告警投递','M2 12h5l3-8 4 16 3-8h5'],
 renew:['自动续期','按服务设置到期前的提前量，关闭后仍可手动申请','M3 11a9 9 0 0 1 16-5l2 3M21 4v5h-5M21 13a9 9 0 0 1-16 5l-2-3M3 20v-5h5'],
 jobs:['签发任务','最近 80 条手动申请与自动续期任务','M7 5H4v16h16V5h-3M8 3h8v4H8zM8 11h8M8 16h6'],
 dns:['DNS 管理','管理授权区域的 A、AAAA、CNAME 和 TXT 记录','M2 12a10 10 0 1 0 20 0 10 10 0 1 0-20 0M2 12h20M12 2q-9 10 0 20 9-10 0-20'],
 endpoints:['终端管理中心','管理 Windows 与 Linux 设备，查看 VPN 分流和内网连通性','M3 4h18v12H3zM12 16v4M7 20h10'],
 recovery:['备份与灾难恢复','加密备份、NAS 维护窗口与辅助 DNS','M12 3a9 9 0 1 1-9 9M3 4v8h8M12 8v5l3 2'],
 server:['服务器管理','管理 SSH 部署目标与服务，检查连接和部署配置','M3 3h18v7H3zM3 14h18v7H3zM7 6h1M7 17h1'],
 users:['统一身份管理','管理 Keycloak 用户、用户组和应用访问权限','M5 8a4 4 0 1 0 8 0 4 4 0 1 0-8 0M2 21v-2q0-5 7-5t7 5v2M16 4q6 4 0 8M18 15q4 1 4 6']
};
const states={Queued:'排队中',Connecting:'连接中',GeneratingCsr:'生成请求',CreatingOrder:'创建订单',AwaitingChallenge:'验证域名',Signing:'签发中',Staging:'准备部署',Activating:'启用中',Verifying:'验证中',Succeeded:'已完成',Failed:'失败',FailedRolledBack:'已回滚',RollbackFailed:'回滚失败',Cancelled:'已取消'};
let session,refreshing,model,services=[],certs=[],jobs=[],admin,operator,page='home',zone='',records=[],users=[],offset=0,query='',epoch=0,poll,timer;
const secureSession=location.protocol==='https:';
const workspace=globalThis.TFWorkspace;
let member,activity,dnsStats;
if(workspace)Object.assign(pages,{
 desk:['工作台','',pages.home[2]],profile:['个人中心','',pages.users[2]],
 alerts:['告警中心','最近 100 条证书告警与投递记录','M6 9a6 6 0 0 1 12 0v5l2 3H4l2-3zM10 20h4'],
 audit:['操作审计','最近的证书任务、部署版本和吊销记录',pages.jobs[2]],
 cloud:['','','M6 18a5 5 0 0 1-1-10A7 7 0 0 1 19 10a4 4 0 0 1-1 8z'],
 mail:['','','M2 5h20v14H2zM2 5l10 8 10-8']
});
let ca,lifecycle;
let health=new Map(),scan=0,scanning=false,recovery={};
const icon=k=>'<svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="'+pages[k][2]+'"/></svg>';
const btn=(a,label,id='',style='link')=>'<button type="button" class="'+style+'" data-action="'+a+'" data-id="'+esc(id)+'">'+esc(label)+'</button>';
const tag=(label,tone='')=>'<span class="tag '+tone+'">'+esc(label)+'</span>';
const date=x=>x?new Date(x).toLocaleString('zh-CN',{hour12:false}):'—';
const policyModes={auto:'自动识别',native:'VPN 原生接管',managed:'TrustForge 接管'};
const policyMode=p=>p.mode||(p.openVPNNative===undefined?'auto':p.openVPNNative?'native':'managed');
const field=(key,label,value='',type='text',attrs='required')=>'<label>'+label+'<input name="'+key+'" type="'+type+'" value="'+esc(value)+'" '+attrs+'></label>';
const select=(key,label,options,current)=>'<label>'+label+'<select required name="'+key+'">'+Object.entries(options).map(([v,t])=>'<option value="'+esc(v)+'" '+(v===current?'selected':'')+'>'+esc(t)+'</option>').join('')+'</select></label>';
const table=(title,head,rows,tools='',empty='暂无数据')=>'<section class="panel"><div class="bar"><h2>'+esc(title)+'</h2>'+tools+'</div><div class="scroll"><table><thead><tr>'+head.split('|').map(h=>'<th>'+h+'</th>').join('')+'</tr></thead><tbody>'+rows.join('')+'</tbody></table></div>'+(!rows.length?'<div class="empty">'+esc(empty)+'</div>':'')+'</section>';
const row=(...cells)=>'<tr>'+cells.map(c=>'<td class="wrap">'+c+'</td>').join('')+'</tr>';
let resourceScan=null;
const archived=id=>model?.inventory?.archives?.find(x=>x.id===id);
const currentServices=()=>services.filter(s=>!archived(s.id));
const stateLabels={ok:'解析匹配',missing:'解析缺失',mismatch:'地址不一致',complex:'多记录或受保护',shared:'共享或多域名',manual:'需人工核对',core:'平台服务'};
const operations={realign:'按登记地址修复',repair:'修复解析',move:'变更 IP',archive:'归档并保留解析',detach:'归档并删除解析',restore:'恢复服务',retire:'永久退役',primary:'平台 IP 迁移'};
const resource=id=>resourceScan?.rows.find(x=>x.id===id);
const nameOf=s=>'<strong>'+esc(s.name)+'</strong><small>'+esc(s.sans.join(' · '))+'</small>';
function toast(text){clearTimeout(timer);$('#toast').textContent=text;$('#toast').hidden=false;timer=setTimeout(()=>$('#toast').hidden=true,5000)}
function reset(){
 member=activity=dnsStats=null;admin=operator=false;
 scan++;scanning=false;health.clear();refreshing=null;
 try{sessionStorage.removeItem('trustforge.page')}catch{}
 epoch++;clearTimeout(poll);session=null;model=null;services=[];jobs=[];certs=[];records=[];users=[];page='home';zone='';query='';offset=0;
 $('dialog').close();$('#fields').replaceChildren();$('#content').replaceChildren();$('#app').hidden=true;$('#login').hidden=false;
}
async function login(body){
 if(workspace)body={...body,portal:true};
 const r=await fetch('/api/v1/session'+(secureSession?'/browser':''),{method:'POST',headers:{'Content-Type':'application/json','X-TrustForge-Console':'1'},body:JSON.stringify(body)});
 if(body.restore&&(r.status===204||r.status===401))return null;
 if(!r.ok)throw Error(r.status===401?'账号或密码错误，或登录已过期':r.status===429?'登录过于频繁，请稍后再试':'本地身份服务连接失败');
 if(body.logout)return;
 const t=await r.json();return {...t,sso:t.sso??!!body.sso,until:Date.now()+1000*(t.seconds-30)};
}
async function api(path,method='GET',data,key){
 if(!session)throw Error('请先登录');
 const current=session;
 if(current.until<Date.now()){
  refreshing??=login(secureSession?{restore:true}:{refreshToken:current.refresh,sso:current.sso}).finally(()=>refreshing=null);
  try{const t=await refreshing;if(!t||t.generation!==current.generation)throw Error('会话已变更，请重新登录');if(session===current)session=t}
  catch(e){if(session===current)reset();throw e}
 }
 const token=session?.access;
 if(!token)throw Error('登录已过期');
 const headers={Authorization:'Bearer '+token};
 if(data)headers['Content-Type']='application/json';
 if(key)headers['Idempotency-Key']=key;
 const r=await fetch('/api/v1/'+path,{method,headers,body:data?JSON.stringify(data):undefined,cache:'no-store'});
 if(token!==session?.access)throw Error('登录状态已变更');
 if(r.status===401){reset();throw Error('登录已过期，请重新登录')}
 if(!r.ok){
  const p=await r.json().catch(()=>({}));
  throw Error(({service_job_active:'该服务已有任务正在执行',no_active_certificate:'没有可吊销的证书',certificate_fingerprint_mismatch:'当前证书与所选证书不一致，请刷新后重试',service_disabled:'该服务已停用',certificate_material_missing:'找不到已签发的证书文件'})[p.error]||p.error||p.detail||
   (p.errors&&Object.values(p.errors).flat().join(' '))||({403:'当前账号没有操作权限',404:'未找到对应资源',409:'资源状态已改变，请刷新'})[r.status]||'请求失败 '+r.status);
 }
 if(r.status===204)return;
 return path==='workspace/installer'||path.includes('/pem?')||path.startsWith('admin/ca-client/')?r.blob():r.json();
}
$('#signin').onsubmit=async e=>{
 e.preventDefault();const f=e.target;f.querySelector('button').disabled=true;f.querySelector('output').textContent='';
 try{session=await login(Object.fromEntries(new FormData(f)));f.dataset.user=f.elements.username.value;f.reset();await load()}
 catch(err){reset();f.querySelector('output').textContent=err.message}
 finally{f.querySelector('button').disabled=false}
};
$('#logout').onclick=async()=>{
 if(workspace)return workspace.logout().catch(()=>toast('请确认身份服务已退出'));
 const {refresh:refreshToken,sso}=session;reset();
 try{await login({refreshToken,sso,logout:true})}catch{$('#signin output').textContent='无法确认服务器已退出，请关闭浏览器并检查连接'}
};

async function configureSso(){
 const params=new URLSearchParams(location.hash.slice(1));
 const callback=params.has('code')||params.has('error');
 const button=$('#sso'),form=$('#signin'),key='trustforge.pkce';
 const fail=message=>{form.querySelector('output').textContent=message};
 if(callback){
  history.replaceState(null,'',location.pathname);
  form.querySelector('button').disabled=true;
 }
 try{
  const saved=callback?sessionStorage.getItem(key):null;
  if(callback)sessionStorage.removeItem(key);
  const response=await fetch('/api/v1/session/sso',{cache:'no-store'});
  if(response.status===204&&!callback)return;
  if(response.status!==200)throw Error();
  const {issuer,redirect,clientId}=await response.json();
  if(redirect!==location.origin+'/'||!crypto.subtle){
   fail('单点登录请使用 '+redirect);
   return;
  }
  button.hidden=false;
  button.onclick=async()=>{
   try{
    const encode=bytes=>btoa(String.fromCharCode(...bytes)).replace(/\+/g,'-').replace(/\//g,'_').replace(/=+$/,'');
    const random=()=>encode(crypto.getRandomValues(new Uint8Array(32)));
    const state=random(),verifier=random();
    const digest=await crypto.subtle.digest('SHA-256',new TextEncoder().encode(verifier));
    sessionStorage.setItem(key,JSON.stringify({state,verifier,issuer,expires:Date.now()+600000}));
    const query=new URLSearchParams({client_id:clientId,redirect_uri:redirect,response_type:'code',
     response_mode:'fragment',scope:'openid',state,code_challenge_method:'S256',code_challenge:encode(new Uint8Array(digest))});
    location.assign(issuer+'/protocol/openid-connect/auth?'+query);
   }catch{fail('无法启动单点登录，请允许浏览器使用会话存储')}
  };
  if(!callback){
   if(params.get('sso')==='portal'){
    history.replaceState(null,'',location.pathname);
    await button.onclick();
   }
   return;
  }
  const pending=JSON.parse(saved);
  if(!pending||pending.expires<Date.now()||pending.issuer!==issuer||pending.state!==params.get('state')||
     (params.has('iss')&&params.get('iss')!==issuer)||params.has('error')||!params.get('code'))throw Error();
  session=await login({sso:true,code:params.get('code'),verifier:pending.verifier});
  delete form.dataset.user;
  await load();
 }catch{
  if(callback){reset();fail('单点登录失败，请检查平台角色并重新登录')}
 }finally{if(callback)form.querySelector('button').disabled=false}
}
async function start(){
 if(workspace)return workspace.start().catch(workspace.fail);
 const hash=new URLSearchParams(location.hash.slice(1));
 if(secureSession&&hash.get('sso')!=='portal'&&!hash.has('code')&&!hash.has('error')){
  $('#login').hidden=true;
  try{
   session=await login({restore:true});
   if(session){
    try{const last=sessionStorage.getItem('trustforge.page');if(Object.hasOwn(pages,last))page=last}catch{}
    await load();return;
   }
  }catch(e){if(model){toast(e.message);return}reset();$('#signin output').textContent=e.message}
  $('#login').hidden=false;
 }
 if(location.pathname!=='/emergency')await configureSso();
}
start();
$('#menu').onclick=()=>$('aside').classList.toggle('open');
$('#reload').onclick=()=>load().then(()=>page==='health'&&inspectAll()).catch(e=>toast(e.message));
function nav(){
 if(workspace){
  const links=workspace.menu(member.roles);
  const groups={home:workspace.t('基础设施','Infrastructure'),users:workspace.t('身份与权限','Identity'),health:workspace.t('系统运维','Operations')};
  $('nav').innerHTML=links.map(k=>(groups[k]?'<small>'+groups[k]+'</small>':'')+
   '<button data-action="go" data-id="'+k+'" class="'+(page===k?'active':'')+'">'+icon(k)+workspace.navTitle(k)+'</button>').join('');
  $('#account').textContent=member.name;
  $('#role').textContent=member.roles.map(r=>roles[r]).filter(Boolean).join(' · ')||workspace.t('普通用户','Member');
  $('#crumb').textContent=$('#title').textContent=workspace.navTitle(page);
  $('#subtitle').textContent=pages[page][1];
  return;
 }
 $('nav').innerHTML=Object.keys(pages).filter(k=>admin||!['dns','users','endpoints','recovery'].includes(k)).map(k=>
  (k==='cert'?'<small>证书服务</small>':k===(admin?'dns':'server')?'<small>基础设施</small>':'')+
  '<button data-action="go" data-id="'+k+'" class="'+(page===k?'active':'')+'">'+icon(k)+pages[k][0]+'</button>').join('');
 $('#account').textContent=model.name||$('#signin').dataset.user||model.subject;
 $('#role').textContent=model.roles.map(r=>roles[r]).filter(Boolean).join(' · ');
 $('#crumb').textContent=$('#title').textContent=pages[page][0];$('#subtitle').textContent=pages[page][1];
}
async function load(){
 const id=++epoch;clearTimeout(poll);
 if(workspace){
  const me=await api('workspace');if(id!==epoch)return;
  member=me;
  if(!workspace.menu(me.roles).includes(page))page='desk';
  if(page==='desk'||page==='profile'){
   admin=operator=false;model=null;services=[];certs=[];jobs=[];records=[];users=[];activity=null;
   sessionStorage.setItem('trustforge.page',page);
   $('#app').hidden=false;$('#login').hidden=true;nav();
   $('#actions').replaceChildren();$('#content').innerHTML=workspace.content(me);
   return;
  }
 }
 const m=await api('console');if(id!==epoch)return;
 model=m;({services,certificates:certs,jobs}=m.inventory);admin=m.roles.includes('PlatformAdmin');operator=admin||m.roles.includes('CertificateOperator');
 if(!admin&&['users','dns','endpoints','recovery'].includes(page))page='home';
 try{sessionStorage.setItem('trustforge.page',page)}catch{}
 $('#app').hidden=false;$('#login').hidden=true;nav();
 $('#actions').innerHTML='';$('#content').innerHTML='<div class="empty">正在加载…</div>';
 try{
  if(page==='alerts'||page==='audit'){
   const result=await api(page==='alerts'?'certificate-alerts?limit=100':'audit/export?limit=100');
   if(id!==epoch)return;activity=result;
  }
  if(page==='recovery'){
   const result=await api('admin/recovery');if(id!==epoch)return;recovery=result;
  }
  if(admin&&['ca','alerts','endpoints'].includes(page)){
   const result=await api('admin/ca-lifecycle');if(id!==epoch)return;lifecycle=result;
  }
  if(page==='ca'){
   const status=await api('ca');if(id!==epoch)return;ca=status;
  }
  if(admin&&page==='server'){
   resourceScan=null;
   try{const scan=await api('admin/services/lifecycle');if(id!==epoch)return;resourceScan=scan}
   catch(e){if(id!==epoch)return;toast('资源扫描失败：'+e.message)}
  }
  if(page==='dns'){
   const stats=await api('admin/dns/overview');if(id!==epoch)return;dnsStats=stats;
   if(!m.zones.includes(zone))zone=m.zones[0];
   const list=zone?await api('admin/dns?zone='+encodeURIComponent(zone)):[];if(id!==epoch)return;records=list;
  }
  if(page==='users'){
   const list=await api('admin/users?offset='+offset+'&search='+encodeURIComponent(query));if(id!==epoch)return;users=list;
  }
  render();
  if((['home','jobs','cert'].includes(page)&&jobs.some(j=>!j.finishedAt))||
     (['server','jobs'].includes(page)&&m.checks?.some(r=>!r.checkedAt)))
   poll=setTimeout(()=>{if(!$('dialog').open)load().catch(e=>toast(e.message))},4500);
 }catch(e){if(id===epoch)$('#content').textContent=e.message;throw e}
}
function certStatus(c){
 if(!c)return ['未签发',''];
 if(c.revocation)return c.revocation==='Revoked'?['已吊销','bad']:['吊销处理中','warn'];
 const t=Date.parse(c.certificateNotAfter)-Date.now();
 if(!Number.isFinite(t))return ['未知',''];
 return t<=0?['已过期','bad']:t<=30*86400000?['30 天内到期','warn']:['有效','good'];
}
const teamName=t=>t.name==='stalwart'?'Mailnora 邮诺（stalwart）':t.name;
const applications={'trustforge-web':'TrustForge · 审计员',nextcloud:'Nextcloud',stalwart:'Mailnora 邮诺',technitium:'Technitium DNS'};
const delivery={Delivered:'已投递',Pending:'待投递',Failed:'投递失败'};
const abnormal=r=>!!r&&(r.error||r.issues.length||r.live.some(x=>x.issues.length));
function healthPanel(actions,search){
 const results=currentServices().map(s=>health.get(s.id)).filter(Boolean);
 const total=currentServices().length,errors=results.filter(abnormal).length,active=results.filter(r=>r.running).length;
 actions.innerHTML=scanning?tag('正在检查 '+results.length+' / '+total,'warn'):btn('inspect','检查全部服务器','','primary');
 const summary=[['server','已检查',results.length+' / '+total],['health','需要处理',errors],['jobs','任务进行中',active],
  ['renew','已启用 30 天续期',results.filter(r=>r.enabled&&r.renewalEnabled&&r.leadDays===30).length]];
 const metrics='<div class="metrics">'+summary.map(([k,label,n])=>'<div class="metric">'+icon(k)+label+'<b>'+n+'</b></div>').join('')+'</div>';
 const rows=currentServices().map(s=>{
  const r=health.get(s.id);
  const check=scanning?'':btn('inspect','检查',s.id);
  if(!r||r.error)return row(nameOf(s),r?tag(r.error,'bad'):tag(scanning?'检查中':'待检查'),'—','—','—',check);
  const renew=tag(r.enabled&&r.renewalEnabled?'提前 '+Number(r.leadDays.toFixed(3))+' 天':'未启用',r.enabled&&r.renewalEnabled&&r.leadDays===30?'good':'warn')+
   '<small>进入窗口<br>'+date(r.due)+'</small>';
  const retry=r.retry?tag(states[r.retry.state]||r.retry.state,r.retry.state==='Succeeded'?'good':'warn'):
   r.next?tag('最早可重试','warn')+'<small>'+date(r.next)+'</small>':r.lastFailure?'无关联重试':'暂无失败记录';
  const alert=r.failureAlert||r.lastAlert;
  const state=abnormal(r)?tag('需处理','bad'):r.running?tag('执行中','warn'):tag('正常','good');
  const live=r.live.map(x=>'<small>'+esc(x.domain)+' · '+x.port+'</small>'+
   (x.days!=null?'<strong>'+x.days+' 天</strong> · '+(Date.parse(x.expires)<=Date.now()?'已过期':'剩余 '+Math.floor((Date.parse(x.expires)-Date.now())/86400000)+' 天')+'<small>'+date(x.expires)+'</small>':'')+
   (x.issues.length?tag(x.issues.join('、'),'bad'):tag('验证通过','good'))).join('<hr>')||'未取得在线证书';
  return row(nameOf(s)+state+'<small>'+esc(r.issues.join(' · '))+'</small><small>'+date(r.checkedAt)+'</small>',live,renew,
   retry+'<small>最近任务 · '+esc(states[r.latest?.state]||'暂无')+'</small>',
   alert?tag(delivery[alert.deliveryState]||alert.deliveryState,alert.deliveryState==='Delivered'?'good':'warn')+'<small>'+date(alert.occurredAt)+'</small>':'暂无告警',
   btn('report','详情',s.id)+check+(operator&&!scanning&&(r.repair.issue||r.repair.policy)?btn('repair','一键修复',s.id,'primary'):''));
 });
 return metrics+table('服务检查结果','服务 / 检查时间|在线证书 / 到期时间|自动续期|失败重试|告警|操作',rows,search)+
  '<p>按登记地址与域名验证证书。检查不会修改服务器。重试和告警显示最近一次自动续期失败的记录，详情中可查看错误阶段及指纹。</p>';
}
async function inspectAll(id){
 if(scanning)return;
 const run=++scan,queue=currentServices().filter(s=>!id||s.id===id);
 scanning=true;
 for(const s of queue)health.delete(s.id);
 function paint(){
  if(page!=='health'||run!==scan||!session)return;
  const filter=$('#filter')?.value||'';
  render();
  if(filter){$('#filter').value=filter;$('#filter').oninput({target:$('#filter')})}
 }
 paint();
 async function worker(){
  while(queue.length&&run===scan&&session){
   const s=queue.shift();
   let result;
   try{result=await api('services/'+s.id+'/health','POST')}catch(e){result={error:e.message}}
   if(run!==scan)return;
   health.set(s.id,result);paint();
  }
 }
 try{await Promise.all(Array.from({length:4},worker))}
 finally{if(run===scan){scanning=false;paint()}}
}
function reportHtml(r){
 const job=j=>j?esc(states[j.state]||j.state)+' · '+date(j.createdAt)+'<small>'+esc(j.failureStage)+' '+esc(j.id)+'</small>':'无';
 const alert=a=>a?esc(a.kind)+' · '+esc(delivery[a.deliveryState]||a.deliveryState)+' · '+a.attemptCount+' 次 · '+date(a.occurredAt):'无';
 return '<p>后台证书到期 '+date(r.expires)+'</p><code class="wrap">'+esc(r.fingerprint||'无活动证书')+'</code>'+
  r.live.map(x=>'<p>'+esc(x.domain)+' · '+x.port+' · '+esc(x.issues.join('，')||'验证通过')+'</p><code class="wrap">'+esc(x.fingerprint||'未取得指纹')+'</code>').join('')+
  '<p>每 '+r.scanMinutes+' 分钟扫描，自动任务结束后至少间隔 '+r.retryMinutes+' 分钟。</p>'+
  '<p>最近任务　'+job(r.latest)+'</p><p>最近自动续期失败　'+job(r.lastFailure)+'</p><p>关联重试　'+job(r.retry)+'</p>'+
  '<p>失败告警　'+alert(r.failureAlert)+'</p><p>最新告警　'+alert(r.lastAlert)+'</p>'+
  '<p>端口不通请检查开机状态、防火墙和监听配置。投递失败请检查内网告警接收端。无失败记录时无法从历史确认重试是否执行。</p>';
}
function rotationPanel(){
 if(!admin||!lifecycle?.available)return '';
 const {state:s,devices,history,proposal}=lifecycle;
 const phases={idle:'监测中',sign:'等待离线签名',publish:'等待分发审批',activate:'并行信任 · 等待切换审批'};
 const ready=devices.filter(d=>d.ready).length,now=Date.now()/1000;
 const notices=[...s.alerts];
 if(now-s.updated>600)notices.push('巡检超过 10 分钟未更新，请检查 trustforge-ca.timer');
 for(const d of devices){
  if(d.status==='failed')notices.push(d.name+' 安装失败');
  if(d.seen&&now-d.seen>86400)notices.push(d.name+' 超过 24 小时未回报');
 }
 const alerts=notices.length?table('CA 与终端告警','异常项',notices.map(n=>row(tag(n,'warn')))):'';
 if(page==='alerts')return alerts;
 const controls=s.phase==='idle'?btn('rotation','生成签名请求','request'):
  s.phase==='sign'?'':btn('rotation',s.phase==='publish'?'审批分发':'审批切换',proposal,'primary');
 const details=[row('当前阶段',esc(phases[s.phase]),controls),
  row('到期倒计时','根证书 '+s.rootDays+' 天 · 中间证书 '+s.issuerDays+' 天','最近巡检 '+date(s.updated*1000)),
  row('独立签名公钥 · SHA-256',esc(s.pin||'未固定，请先在本机执行 trustforge-ca pin'),'请通过独立渠道核对')];
 if(s.phase==='sign')details.push(row('离线请求 SHA-256',esc(s.requestHash),btn('caDownload','下载签名请求','request.json')+'签名后执行 trustforge-ca stage'));
 details.push(row('终端安装文件',btn('caDownload','Windows x64','trustforge-agent.exe')+btn('caDownload','PowerShell 安装脚本','install-windows.ps1'),
  btn('caDownload','Linux x64','trustforge-agent')+btn('caDownload','Linux 安装脚本','install-linux.sh')));
 if(s.pin)details.push(row('离线介质',btn('caDownload','签名公钥','signing.pem'),s.distributed?btn('caDownload','已批准更新包 · 第 '+s.distributed+' 代','update.json'):'尚未分发'));
 if(['publish','activate'].includes(s.phase))details.push(row('候选根 SHA-256',esc(s.candidate),'第 '+s.counter+' 代'),row('签名包 SHA-256',esc(s.digest),'两名不同管理员须在 24 小时内分别确认'));
 return alerts+table('CA 生命周期','项目|状态|操作与说明',details)+
  table('信任设备 · '+(s.phase==='activate'?ready+'/'+devices.length+' 已确认':devices.length+' 台登记'),'设备|安装结果|证书指纹|最近回报',
   devices.map(d=>row(esc(d.name)+btn('retireCA','注销',d.id),tag(d.ready?'已确认':({new:'未上线',installed:'已安装',failed:'安装失败',check:'已连接'})[d.status],d.ready?'good':d.status==='failed'?'bad':''),esc(d.fingerprint||'—'),d.seen?date(d.seen*1000):'—')),
   s.pin?btn('rotation','登记设备','enroll','primary'):'')+
  table('近期审批','管理员|阶段与任务编号|时间',history.map(v=>row(esc(v.user),esc(v.proposal)+' '+tag(v.complete?'已复核':'发起'),date(v.at*1000))));
}
function caPanel(actions){
 if(!ca?.configured)return '<div class="notice">本机尚未配置 CA 门户，请按操作文档完成一体化升级。</div>';
 const link=(url,label)=>'<a target="_blank" rel="noopener noreferrer" href="'+esc(url)+'">'+esc(label)+'</a>';
 const status=ok=>ok?tag('正常','good'):tag('检查失败','bad');
 const site=services.find(s=>s.host==='127.0.0.1'&&s.healthCheckId==='nginx-health-ca'&&s.chainPath==='/etc/nginx/trustforge/ca/current/chain.pem');
 actions.innerHTML=btn('go','证书健康检查','health')+link(ca.origin,'打开证书门户 ↗');
 const item=(name,c,file)=>{
  const left=Math.ceil((Date.parse(c.until)-Date.now())/86400000);
  return row('<strong>'+name+'</strong><small>'+esc(c.subject)+'</small>'+link(ca.origin+file,'下载 PEM')+
   (file==='root.crt'?' · '+link(ca.origin+'root.cer','下载 DER'):''),
   date(c.from)+'<small>至 '+date(c.until)+'</small>'+
   (Date.parse(c.from)>Date.now()?tag('尚未生效','bad'):left<=0?tag('已过期','bad'):tag('剩余 '+left+' 天',left<=90?'warn':'good')),
   '<code>'+esc(c.fingerprint.match(/../g).join(':'))+'</code>');
 };
 return table('服务检查','检查项|当前状态|访问地址',[
  row('证书门户 · 根证书比对',status(ca.portal),link(ca.origin,ca.origin)),
  row('step-ca',status(ca.healthy),esc(new URL('/health',ca.directory).href)),
  row('ACME · DNS-01',status(ca.acme),esc(ca.directory)),
  row('吊销列表 · 下载',ca.crlEnabled?status(ca.crlAvailable):tag('未启用'),link(ca.crl,ca.crl))
 ])+table('信任链','证书|有效期|SHA-256 指纹',[
  item('根证书',ca.root,'root.crt'),item('中间证书',ca.intermediate,'intermediate.crt')
 ])+table('签发与恢复','项目|说明',[
  row('ACME 默认有效期（部署时）',ca.duration==='2160h'?'90 天':esc(ca.duration||'继承 CA 配置')),
  row('门户自动续期',site?.enabled&&site.renewalEnabled?'提前 '+minutes(site)/1440+' 天':tag('未托管或未开启','warn')),
  row('备份与恢复','维护窗口内停止签发，离线加密备份 /etc/step-ca、平台配置和数据库。恢复后核对原根指纹，按操作文档重新生成门户并检查续期。')
 ]);
}
const drLabels={backup:'本机加密备份',nas:'NAS 加密备份',verify:'本机全量校验','check-nas':'NAS 全量校验',sync:'启用主区传送和通知',probe:'核对主从序列号',disable:'关闭定时备份',daily:'设置每日 NAS 备份'};
function recoveryPanel(actions){
 if(!recovery.available)return '<div class="notice">未安装恢复工具，请按操作手册完成一体机升级。</div>';
 const s=recovery.state||{},p=s.peer,e=s.dns||{},c=s.current;
 const op=k=>btn('dr',drLabels[k],k);
 const badge=v=>v?tag(esc(v.result),v.result==='成功'?'good':v.finished?'bad':'warn')+(v.snapshot?'<small>快照 '+esc(v.snapshot)+'</small>':''):'尚无记录';
 actions.innerHTML=btn('dr','立即加密备份','backup','primary')+op('nas');
 return '<div class="notice">备份会短暂停止 DNS、平台、Keycloak 和 CA。请先确认备用解析可用并进入维护窗口。请离线保管 /etc/trustforge-dr，恢复仅限服务器命令行。</div>'+
 table('任务状态','操作|时间|进度',[
  row(esc(drLabels[c?.action]||c?.action||'暂无操作'),date(c?.started),badge(c)),
  ...(recovery.pending?[row(esc(recovery.pending),'—','等待执行')]:[])])+
 table('加密仓库','目标|上次成功备份|最近备份操作|上次全量校验|操作',['backup','nas'].map((k,i)=>{
   const v=i?'check-nas':'verify';
   return row(i?'NAS · /mnt/trustforge-backup':'本机',date(s.lastSuccess?.[k]),badge(s[k])+'<small>'+date(s[k]?.finished)+'</small>',badge(s[v])+'<small>'+date(s[v]?.finished)+'</small>',op(v));
 }))+
 table('定时备份','周期|准备条件|操作',[row(s.hour==null?'已关闭':'每日 '+s.hour+':00（服务器本地时间）','先挂载 NAS 并运行 sudo trustforge-dr init --nas',op('daily')+(s.hour==null?'':op('disable')))])+
 table('DNS 主从同步','主区|辅助机|主 / 从 SOA|最近检查|操作',p?[row(esc(p.zone),esc(p.address),esc((e.primary??'—')+' / '+(e.secondary??'—')),badge(e)+'<small>'+date(e.finished)+'</small>',op('sync')+op('probe'))]:[],'请先配置两端 TSIG 和辅助区，在主机用 trustforge-dr peer 绑定辅助机。');
}
function endpointPanel(actions,search){
 if(!lifecycle?.available)return '<div class="notice">请先启用 CA 生命周期管理。</div>';
 const ds=lifecycle.devices, vpn={openvpn:'OpenVPN',sangfor:'深信服 SSL VPN',huawei:'华为防火墙 VPN',multiple:'多个隧道同时连接'}, modes={native:'VPN 原生',primary:'主 DNS',secondary:'备用 DNS',offline:'未匹配 VPN',disabled:'未配置分流',conflict:'配置冲突',unreachable:'主备均不可达'};
 const recent=d=>d.heartbeat*1000>Date.now()-600000;
 const check=(name,ok)=>tag(name+(ok?' ✓':' ×'),ok?'good':'bad');
 actions.innerHTML=btn('go','刷新','endpoints')+btn('networkPolicy','手动策略')+btn('publishPolicy','统一下发策略','','primary')+btn('rotation','登记设备','enroll','primary');
 const p=lifecycle.policy;
 return table('办公终端策略','版本|域名 / 模式|DNS|操作',[row('v'+(lifecycle.revision||0),p?esc(p.domain)+' · '+esc(policyModes[policyMode(p)]):'未启用',p?esc([p.primary,p.secondary].filter(Boolean).join(' / ')):'—',p?btn('withdrawPolicy','撤回'):'—')])+
 ((lifecycle.waiting||[]).length?table('待确认的办公电脑','申请人|计算机名|设备编号|操作',lifecycle.waiting.map(d=>row(esc(d.user),esc(d.name),esc(d.id.slice(0,12)),btn('accept','批准',d.id)+btn('reject','拒绝',d.id)))):'')+
 table('终端 · '+ds.filter(recent).length+' / '+ds.length+' 最近 10 分钟在线','设备 / 系统|VPN 分流|DNS 探测|最近网络回报|最近诊断|操作',ds.map(d=>{
  const n=d.network,t=d.diagnostic;
  return row('<strong>'+esc(d.name)+'</strong><small>'+esc(d.user||'—')+'</small><small>'+esc(n?.os||'未回报')+(n?.revision?' · v'+esc(n.revision):'')+'</small>',
   n?esc(vpn[n.vpn?.replace('-native','')]||'')+'<small>'+esc([n.adapter,n.prefix].filter(Boolean).join(' · '))+'</small>'+tag(modes[n.mode],['native','primary'].includes(n.mode)?'good':'warn'):'—',
   n?.mode==='native'?check('系统解析',n.system):['primary','secondary','unreachable'].includes(n?.mode)?check('主',n.primary)+(n.hasBackup?check('备',n.secondary):''):'—',
   n?date(d.heartbeat*1000)+(recent(d)?'':tag('已过期','warn')):'等待新版客户端',
   d.pending?'等待终端响应':t?check('系统解析',t.system)+check('HTTPS',t.https)+'<small>'+date(d.tested*1000)+'</small>':'—',
   (d.pending?'':btn('diagnoseEndpoint','一键诊断',d.id))+btn('retireCA','注销',d.id));
 }),search,'员工在工作台首页下载 Windows 安装程序，安装后在此批准。')+
 table('客户端与接入','平台|下载|说明',[
 row('Windows x64',btn('caDownload','下载 MSI','TrustForgeEndpoint.msi'),'安装后以管理员身份完成登记或迁移。'),
 row('Linux x64',btn('caDownload','客户端','trustforge-agent')+btn('caDownload','安装脚本','install-linux.sh'),'使用 systemd-resolved，需独立 VPN 网卡。'),
 row('离线签名公钥',lifecycle.state.pin?btn('caDownload','下载公钥','signing.pem'):'请先固定公钥',esc(lifecycle.state.pin||'—'))])+
 '<p>员工在工作台首页下载个人安装包。Windows Server 和 Linux 可使用手动策略。诊断请求有效期 15 分钟，终端能访问工作台时才会回报。断网时请在本机执行 diagnose。</p>';
}
function render(){
 if(workspace&&['desk','profile'].includes(page))return;
 const main=$('#content'), actions=$('#actions');
 let html=!model.worker&&['home','cert','renew'].includes(page)?'<div class="notice">证书任务处理器未启用，新任务将等待处理。</div>':'';
 const search='<input id="filter" type="search" placeholder="搜索名称、域名、地址、负责人或环境" aria-label="筛选列表">';
 if(page==='alerts')html+=table('证书告警','发生时间|服务|级别 / 阶段|摘要|投递 / 尝试次数',activity.map(x=>row(
  date(x.occurredAt),esc(services.find(s=>s.id===x.serviceId)?.name||x.serviceId),
  esc(x.severity+' · '+x.stage),esc(x.summary),tag(delivery[x.deliveryState]||x.deliveryState,x.deliveryState==='Delivered'?'good':'warn')+' × '+x.attemptCount)),search);
 if(page==='audit'){
  actions.innerHTML=btn('exportAudit','导出 JSON','','primary');
  html+=table('证书操作记录','类型|服务|编号|详情',[
   ['签发任务',activity.jobs],['部署版本',activity.deploymentVersions],['吊销记录',activity.revocations]
  ].flatMap(([type,items])=>items.map(x=>row(type,esc(services.find(s=>s.id===x.serviceId)?.name||x.serviceId),esc(x.id),
   '<details><summary>查看记录</summary><pre>'+esc(JSON.stringify(x,null,2))+'</pre></details>'))),search);
 }
 if(page==='recovery')html+=recoveryPanel(actions);
 if(page==='endpoints')html+=endpointPanel(actions,search);
 if(page==='ca')html+=rotationPanel()+caPanel(actions);
 if(page==='alerts')html=rotationPanel()+html;
 if(page==='health')html+=healthPanel(actions,search);
 if(['home','cert'].includes(page)){
  if(operator)actions.innerHTML=btn('issue','＋ 申请证书','','primary');
  if(page==='home'){
   actions.innerHTML+=btn('go','证书健康检查','health');
   const risks=certs.filter(c=>!archived(c.serviceId)&&certStatus(c)[1]!=='good').length;
   html+='<div class="metrics">'+[['server','托管服务',currentServices().length,'按部署目标统计'],['cert','已部署证书',certs.filter(c=>!archived(c.serviceId)).length,'当前部署版本'],['renew','自动续期',services.filter(s=>s.enabled&&s.renewalEnabled).length,'已启用的服务'],['jobs','需要关注',risks,'临近到期、过期或吊销']].map(([k,t,n,h])=>'<div class="metric">'+icon(k)+t+'<b>'+n+'</b><small>'+h+'</small></div>').join('')+'</div>';
  }
  const list=(page==='home'?currentServices():services).map(s=>[s,certs.find(c=>c.serviceId===s.id)]).sort((a,b)=>(Date.parse(a[1]?.certificateNotAfter)||0)-(Date.parse(b[1]?.certificateNotAfter)||0));
  html+=table(page==='home'?'证书概况':'全部证书','服务 / 域名|状态|到期时间|自动续期|操作',(page==='home'?list.slice(0,5):list).map(([s,c])=>
   row(nameOf(s)+(archived(s.id)?tag(archived(s.id).retired?'已退役':'已归档'):''),tag(...certStatus(c)),date(c?.certificateNotAfter),s.enabled&&s.renewalEnabled?'已开启':'已关闭',
    (c?btn('details','详情',s.id)+btn('download','下载',c.jobId):'')+(operator&&s.enabled?btn('issue',c?'重新申请':'申请',s.id):'')+
    (admin&&c&&!c.revocation?btn('revoke','吊销',s.id,'link danger'):''))),page==='home'?btn('go','全部证书 →','cert'):search,'暂无托管服务，请先在服务器管理中登记服务');
 }
 if(['home','jobs','renew'].includes(page)){
  const failed=services.filter(s=>s.enabled&&s.renewalEnabled).filter(s=>{
   const j=jobs.find(x=>x.serviceId===s.id);
   return j?.automatic&&['Failed','FailedRolledBack','RollbackFailed'].includes(j.state);
  });
  if(failed.length)html+='<div role="alert" class="notice">自动续期失败，等待重试。请检查签发任务和部署状态。'+failed.map(s=>esc(s.name)).join('、')+'</div>';
 }
 if(['home','jobs'].includes(page))html+=table('签发任务','服务|开始时间|进度|任务编号',(page==='home'?jobs.slice(0,4):jobs).map(j=>row(
  esc(services.find(s=>s.id===j.serviceId)?.name||j.serviceId),date(j.createdAt),tag(states[j.state]||j.state,!j.finishedAt?'warn':j.state==='Succeeded'?'good':'bad')+
  '<small>'+esc(j.failureStage)+' '+esc(j.failureSummary)+'</small>',esc(j.id))),page==='home'?btn('go','全部任务 →','jobs'):search);
 if(page==='renew')html+=table('续期策略','服务|服务状态|自动续期|提前时间|操作',currentServices().map(s=>row(nameOf(s),s.enabled?'已启用':'已停用',tag(s.renewalEnabled?'已开启':'已关闭',s.renewalEnabled?'good':''),minutes(s)%1440===0?minutes(s)/1440+' 天':minutes(s)+' 分钟',operator?btn('settings','调整策略',s.id):'只读')),search);
 if(page==='server'){
  actions.innerHTML=(admin?btn('go','扫描关联','server')+(resourceScan?btn('batchArchive','批量归档')+btn('primaryMove','平台 IP 迁移'):'')+btn('dnsSetup','配置内网 DNS')+btn('httpsCheck','双向验证')+btn('enroll','＋ 一键接入','','primary'):'')+
    (operator?btn('create','手动登记'):'');
  if(admin&&resourceScan){
   const faults=currentServices().filter(s=>['missing','mismatch','complex','shared','manual'].includes(resource(s.id)?.status));
   if(faults.length)html+=table('关联异常与待核对项','服务 / 域名|登记地址|当前解析|检查结果|处理',faults.map(s=>{
    const x=resource(s.id);
    return row(nameOf(s),esc(s.host),esc(x.value||'—'),tag(stateLabels[x.status],'warn'),
     x.busy?'任务执行中':x.status==='missing'?btn('life-repair','一键修复',s.id):x.status==='mismatch'?btn('life-realign','修复解析',s.id)+btn('life-move','变更 IP',s.id):'请核对 DNS 和证书范围')
   }));
  }
  html+=table('部署目标','服务 / 域名|SSH 地址|负责人 / 环境|状态|操作',currentServices().map(s=>row(nameOf(s),esc(s.host)+':'+s.port,esc(s.owner)+'<small>'+esc(s.environment)+'</small>',tag(s.enabled?'已启用':'已停用',s.enabled?'good':''),btn('config','部署配置',s.id)+(operator?btn('connect','检查连接',s.id)+btn('edit','编辑',s.id):'')+
   (admin&&['ok','missing','mismatch'].includes(resource(s.id)?.status)?btn('life-move','变更 IP',s.id)+btn('life-archive','下线归档',s.id,'link danger'):''))),search);
  if(model.inventory.archives?.length)html+=table('归档与退役','服务 / 域名|归档时间|原续期策略|状态|操作',services.filter(s=>archived(s.id)).map(s=>{
   const item=archived(s.id),x=resource(s.id);
   return row(nameOf(s),date(item.archivedAt),item.renew?'开启':'关闭',tag(item.retired?'已退役':'已归档'),
    !admin||item.retired||!x?'—':btn('life-restore','恢复服务',s.id)+(x.needsRevocation?btn('revoke','吊销证书',s.id,'link danger'):btn('life-retire','永久退役',s.id,'link danger')))
  }));
  if(admin&&resourceScan?.events.length)html+=table('最近生命周期操作','时间|操作|内容|操作人',resourceScan.events.map(e=>row(date(e.occurredAt),esc(operations[e.operation]||e.operation),esc(e.detail),esc(e.actor))));
 }
 if(admin&&['jobs','server'].includes(page)&&model.checks?.length){
  const label=id=>id?services.find(s=>s.id===id)?.name||id:'主机 API';
  const result=(from,to,path,value)=>esc(label(from))+' → '+esc(label(to))+'<small>'+esc(path)+'</small>'+
    tag(value,value.startsWith('OK ')?'good':value==='等待签发'?'warn':'bad');
  html+=table('双向 HTTPS 验证','接入机访问对端|对端访问接入机|检查时间|操作',model.checks.map(r=>row(
    result(r.pair.serviceId,r.pair.peerId,r.pair.peerPath,r.forward),
    result(r.pair.peerId,r.pair.serviceId,r.pair.path,r.reverse),
    r.checkedAt?date(r.checkedAt):'签发后自动验证',r.checkedAt?btn('httpsCheck','重新验证',r.pair.serviceId):'')));
 }
 if(page==='dns'){
  if(dnsStats){
   const s=dnsStats,percent=n=>s.totalQueries?(100*n/s.totalQueries).toFixed(2)+'%':'—';
   html+='<h2>本机 DNS · 近一小时</h2><div class="metrics">'+[
    ['查询总量',s.totalQueries,'服务器失败',s.totalServerFailure],['成功率',percent(s.totalNoError),'域名不存在',s.totalNxDomain],
    ['缓存命中率',percent(s.totalCached),'当前缓存条目',s.cachedEntries],['活跃客户端',s.totalClients,'已拦截',s.totalBlocked]
   ].map(([label,n,detail,count])=>'<div class="metric">'+label+'<b>'+esc(n)+'</b><small>'+detail+' · '+esc(count)+'</small></div>').join('')+'</div>';
  }
  actions.innerHTML=btn('newZone','＋ 新增域名区域','',zone?'':'primary')+(zone?btn('add','＋ 添加域名记录','','primary'):'');
  html+=zone?'<p>添加子域名时只填主机名，例如填写 nas 即可创建 nas.'+esc(zone)+'。管理其他独立域名，请新增域名区域。</p>':'<p>请先新增域名区域。</p>';
  html+=table(zone||'未配置授权区域','域名|类型|记录值|TTL（秒）|操作',records.map((r,i)=>row(esc(r.name),tag(r.type),esc(r.value),r.ttl,r.locked?'受保护':btn('update','编辑',i)+btn('delete','删除',i,'link danger'))),'<select id="zone" aria-label="解析区域">'+model.zones.map(z=>'<option '+(z===zone?'selected':'')+'>'+esc(z)+'</option>').join('')+'</select>'+search);
 }
 if(page==='users'){
  actions.innerHTML=(users.managed?btn('team','＋ 新增用户组'):'')+btn('newuser','＋ 新增用户','','primary');
  html+='<p>身份服务　'+esc(users.issuer)+'　'+tag(users.sso?'已配置单点登录入口':'密码登录')+'</p>';
  if(users.managed){
   html+=table('用户组与应用授权','用户组|允许登录的应用|操作',users.teams.map(t=>row(esc(teamName(t)),
    t.apps.map(k=>tag(applications[k],'good')).join(' ')||'未授权',btn('appgrant','调整授权',t.id))));
   html+='<p>同一用户可加入多个组，权限合并生效。应用还需完成各自的 OIDC 配置。移除授权后，已登录的应用会话可能继续有效。</p>';
  }else html+='<div class="notice">尚未初始化应用授权，请按操作文档运行 setup-identity.py。</div>';
  html+=table('Keycloak 用户','用户名|状态|用户组|直接分配的平台角色|操作',users.rows.map(u=>row(esc(u.username),tag(u.enabled?'已启用':'已停用',u.enabled?'good':''),
   users.teams.filter(t=>u.groups.includes(t.id)).map(t=>tag(teamName(t))).join(' ')||'—',u.roles.map(r=>tag(roles[r])).join(' ')||'未分配',
   u.id===model.subject?'当前账号':(u.enabled?btn('onboard',workspace?.t('入职通知','Onboarding')||'入职通知',u.id):'')+(users.teams.length?btn('member','调整组',u.id):'')+btn('grant','调整角色',u.id)+btn('toggle',u.enabled?'停用':'启用',u.id))),'<form id="lookup"><input name="q" placeholder="搜索用户" value="'+esc(query)+'"><button>查询</button></form>')+
   '<div class="end">'+(offset?btn('prev','上一页'):'')+(users.more?btn('next','下一页'):'')+'</div>';
  html+='<p>平台管理员可管理全部功能。证书操作员可管理服务器、签发和续期。审计员可查看服务、任务并下载公开证书。角色变更在访问令牌更新后生效。</p>';
 }
 main.innerHTML=html;
 if($('#filter'))$('#filter').oninput=e=>main.querySelectorAll('tbody tr').forEach(tr=>tr.hidden=!tr.textContent.toLowerCase().includes(e.target.value.toLowerCase()));
 if($('#zone'))$('#zone').onchange=e=>{zone=e.target.value;$('#reload').click()};
 if($('#lookup'))$('#lookup').onsubmit=e=>{e.preventDefault();query=e.target.elements.q.value;offset=0;$('#reload').click()};
}
function minutes(s){
 const [h,m]=s.renewalLeadTime.split(':');const parts=h.split('.');
 return (parts.length===2?Number(parts[0])*1440:0)+Number(parts.at(-1))*60+Number(m);
}
function modal(title,html,submit,run){
 const dialog=$('dialog'),form=$('#edit'),save=$('#save');
 clearTimeout(poll);form.querySelector('h2').textContent=title;$('#fields').innerHTML=html;
 form.querySelector('output').textContent='';save.hidden=!run;save.textContent=submit||'';$('#cancel').textContent=run?'取消':'关闭';
 form.onsubmit=async e=>{
  e.preventDefault();if(!run||save.disabled)return;
  save.disabled=true;$('#cancel').disabled=$('#close').disabled=true;
  try{
   const message=await run(Object.fromEntries(new FormData(form)));
   dialog.close();toast(message||'已保存');await load().catch(e=>toast(e.message));
  }catch(err){form.querySelector('output').textContent=err.message;if(!dialog.open)toast(err.message)}
  finally{save.disabled=false;$('#close').disabled=$('#cancel').disabled=false}
 };
 dialog.oncancel=e=>{if(save.disabled)e.preventDefault()};
 dialog.onclose=()=>{$('#fields').replaceChildren();form.onsubmit=null;if(!save.disabled&&session&&jobs.some(j=>!j.finishedAt))$('#reload').click()};
 dialog.showModal();
}
$('#cancel').onclick=$('#close').onclick=()=>$('dialog').close();
const healthPaths={'/':'站点首页 /','/healthcheck':'Office /healthcheck','/status.php':'Nextcloud /status.php','/health/ready':'TrustForge /health/ready'};
function peerFields(pair={}){
 const peers=services.filter(s=>s.enabled&&s.sans.length===1&&model.zones.some(z=>s.sans[0].endsWith('.'+z))&&
  /^(10\.|172\.(1[6-9]|2\d|3[01])\.|192\.168\.)/.test(s.host)&&!model.dnsServers.includes(s.host));
 const choices=Object.fromEntries(peers.map(s=>[s.id,s.name+' · '+s.sans[0]]));
 return (pair.serviceId?select('serviceId','接入机',choices,pair.serviceId)+select('dns','主机 API 地址',Object.fromEntries(model.dnsServers.map(ip=>[ip,ip])),pair.dns):'')+
  select('path','接入机检查路径',healthPaths,pair.path||'/')+
  select('peerId','双向验证对端',{local:'主机 API',...choices},pair.peerId||'local')+
  select('peerPath','对端检查路径',healthPaths,pair.peerPath||'/health/ready');
}
function wirePeer(){
 const form=$('#edit').elements;
 form.peerId.onchange=()=>{form.peerPath.value=form.peerId.value==='local'?'/health/ready':'/'};
}
function verifyForm(id){
 const pair=model.checks.find(r=>r.pair.serviceId===id)?.pair||{serviceId:id||'choose'};
 modal('双向 HTTPS 验证','<p>两端分别验证 DNS、系统根 CA、证书域名和 HTTP 响应。不会修改证书或站点。</p><div class="grid">'+peerFields(pair)+'</div>','开始验证',async d=>{
  if(!d.serviceId||d.serviceId===d.peerId)throw Error('请选择两台不同的服务器');
  const r=await api('admin/https-check','POST',{...d,peerId:d.peerId==='local'?null:d.peerId});
  return '正向 '+r.forward+' · 反向 '+r.reverse;
 });
 wirePeer();
}
function enrollForm(dnsOnly){
 if(location.protocol!=='https:'&&!['localhost','127.0.0.1'].includes(location.hostname))
  return toast('请使用 HTTPS 打开管理后台，以保护 SSH 登录凭据');
 if(!model.dnsServers?.length||!model.zones.length)return toast('未检测到主机内网 IP 或 DNS 授权区域');
 if(!dnsOnly&&!model.worker)return toast('请先启用证书任务处理器');
 const zones=model.zones.map(esc).join('、');
 const tip=dnsOnly?'修复子服务器的内网解析和根 CA 信任，不重新签发站点证书。验证域名填需要访问的另一台服务器的完整域名。':
  '自动识别 Apache 或 Nginx，创建或核对 A 记录，配置目标机 DNS，安装助手并申请证书。请确保已有独立的同名站点。正式证书就绪后才切换站点配置。';
 const fingerprint=field('fingerprint','目标机 ED25519 主机指纹','','text','required placeholder="SHA256:…" pattern="SHA256:[A-Za-z0-9+\\/]{43}"');
 const html='<p>'+tip+'</p><div class="grid">'+
   (dnsOnly?'':field('name','服务名称','','text','required maxlength="128"'))+
   field('host','目标服务器内网 IPv4')+field('port','SSH 端口',22,'number','required min="1" max="65535"')+
   select('dns','主机端 DNS',Object.fromEntries(model.dnsServers.map(ip=>[ip,ip])),model.dnsServers[0])+
   field('domain',dnsOnly?'验证域名':'站点完整域名','','text','required placeholder="例如 app.'+esc(model.zones[0])+'"')+
   field('username','SSH 用户（可 sudo）','','text','required autocomplete="off"')+
   field('password','SSH 密码','','password','required autocomplete="new-password"')+
   field('sudoPassword','sudo 密码（默认同 SSH）','','password','autocomplete="new-password"')+
   (dnsOnly?select('trustCa','目标机系统信任库',{'no':'保持现状','yes':'校验并安装本机根 CA'},'yes'):peerFields())+
   '</div>'+fingerprint+'<small>在目标机执行 ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub，复制 SHA256 部分。</small>'+
   '<p>主机根 CA · SHA-256</p><code class="wrap">'+esc(model.caFingerprint?.match(/../g).join(':')||'根证书不可用')+'</code>'+
   '<p>请与主机控制台的指纹比对。提交即确认信任该根 CA，将写入目标系统信任库。'+(dnsOnly?'选择保持现状可跳过安装。':'签发后自动执行双向 HTTPS 验证。')+'</p>'+
   '<p>授权区域　'+zones+'。仅使用本次提供的密码完成接入，不保存密码。DNS 使用 systemd-resolved。</p>';
 modal(dnsOnly?'配置内网 DNS':'一键接入服务器',html,dnsOnly?'配置并验证':'接入并申请证书',async d=>{
   const save=$('#save'),label=save.textContent;
   save.textContent=dnsOnly?'正在验证…':'正在接入…';
   try{
    const trustCa=!dnsOnly||d.trustCa==='yes';
    if(trustCa&&!model.caFingerprint)throw Error('无法读取主机根 CA，请先检查 CA 配置');
    const r=await api('admin/enroll','POST',{...d,port:+d.port,dnsOnly,trustCa,caFingerprint:model.caFingerprint,
     peerId:d.peerId==='local'?null:d.peerId,fingerprint:d.fingerprint.trim()});
    if(dnsOnly)return '目标机解析成功　'+r.domain+' → '+r.expected+(trustCa?' · 根 CA 已验证':'');
    page='jobs';query='';
    return r.web+' 已接入，签发任务　'+(states[r.state]||r.state);
   }finally{
    save.textContent=label;
    $('#fields').querySelectorAll('input[type=password]').forEach(x=>x.value='');
   }
 });
 if(!dnsOnly)wirePeer();
}
function serviceForm(){
 const fields=[['name','服务名称'],['host','主机名或 IP'],['port','SSH 端口',22,'number'],['owner','负责人'],['environment','环境','production'],['sans','域名（逗号分隔）'],['hostKeyFingerprint','SSH 主机指纹（SHA256）'],['sshCredentialRef','SSH 凭据引用','secret://file//etc/trustforge/secrets/'],['base','部署路径（指向 current）','/etc/nginx/trustforge/site/current'],['reloadActionId','重载动作','nginx-reload'],['healthCheckId','健康检查','tls-health-443'],['fileOwner','私钥属主','root'],['fileGroup','私钥属组','root']];
 modal('登记服务','<p>先在目标主机安装部署助手。登记后下载部署配置，放入目标主机再检查连接。</p><div class="grid">'+fields.map(f=>field(...f)).join('')+'</div>','登记服务',async d=>{
  const base=d.base.replace(/\/$/,'');delete d.base;
  const s=await api('services','POST',{...d,port:+d.port,sans:d.sans.split(/[,，]/).map(v=>v.trim()),profileId:'11111111-1111-1111-1111-111111111111',certificatePath:base+'/certificate.pem',chainPath:base+'/chain.pem',privateKeyPath:base+'/private-key.pem',remoteHelperId:'trustforge-certctl-v1',fileMode:'0600',renewalEnabled:true,renewalLeadTime:'30.00:00:00'});
  return s.name+' 已登记，请下载部署配置并检查连接';
 });
}
function saveFile(blob,name){
 const a=document.createElement('a');a.href=URL.createObjectURL(blob);a.download=name;a.click();setTimeout(()=>URL.revokeObjectURL(a.href),10000);
}
function lifecycleDialog(action,s,x){
 if(!x||x.busy)throw Error('关联状态已变化或任务执行中，请稍后刷新');
 const cert=certs.find(c=>c.serviceId===s.id);
 const options=action==='detach'?{detach:operations.detach,dnsOnly:'仅删除解析，保留服务和续期'}:
  action==='archive'&&x.status==='ok'?{archive:operations.archive,detach:operations.detach}:null;
 const hint={realign:'核验登记主机后，将当前解析改回登记 IP。请确认该域名未使用反向代理或负载均衡。',move:'请先迁移业务主机。验证新地址 SSH 指纹和助手后更新登记与唯一 A 记录。',repair:'核对部署助手后，将使用登记地址补建 A 记录。',restore:'验证原服务器后恢复服务和原续期策略，缺失的解析会补建。',retire:'永久退役后不能恢复，仍保留历史。不会删除远端文件。'};
 return modal(operations[action],nameOf(s)+'<p>SSH '+esc(s.host)+' · DNS '+esc(x.value||'缺失')+' · 续期'+(s.renewalEnabled?'已开启':'已关闭')+'</p>'+
  '<p>证书 '+(cert?esc(certStatus(cert)[0])+' · '+date(cert.certificateNotAfter):'未部署')+'</p>'+
  (options?select('choice','处理方式',options,action):'')+
  (action==='move'?field('address','新业务 IPv4',x.status==='mismatch'?x.value:''):'')+
  '<p>'+ (hint[action]||'归档停止签发、续期及巡检，保留证书和历史。吊销需单独确认。')+'</p>'+
  (action==='repair'?'':field('confirm','输入服务名称确认')),'确认操作',async d=>{
   if(action!=='repair'&&d.confirm!==s.name)throw Error('服务名称不匹配');
   if(d.choice==='dnsOnly'){
    const r=records.find(r=>r.type==='A'&&r.value===x.value&&r.name.toLowerCase()===s.sans[0].toLowerCase());
    if(!r)throw Error('记录已变化');
    await api('admin/dns','POST',{...r,zone:x.zone,action:'delete'});return '已仅删除 DNS 记录';
   }
   const result=await api('admin/services/lifecycle','POST',{action:d.choice||action,id:s.id,updatedAt:s.updatedAt,expected:x.value,address:d.address,confirm:s.name});
   health.delete(s.id);return result.message;
  });
}
async function act(a,id){
 if(a==='pairPC'&&workspace){
  const {code}=await api('workspace/pair','POST',{});
  modal(workspace.t('设备配对码','Device pairing code'),'<p>'+workspace.t('仅限本机安装窗口使用，10 分钟内有效，重新生成会使前一个码失效。不要发给他人。','Paste only into Setup on this PC. Valid for 10 minutes or until replaced. Never share this code.')+'</p><input readonly id="copyText" value="'+esc(code)+'">'+btn('copyOnboard',workspace.t('复制','Copy')));
  return;
 }
 if(a==='copyOnboard'){
  const field=$('#copyText');field.select();
  try{await navigator.clipboard.writeText(field.value);toast(workspace?.t('已复制','Copied')||'已复制')}
  catch{toast('请按 Ctrl+C 复制')}
  return;
 }
 if(a==='onboard'){
  const user=users.rows.find(x=>x.id===id&&x.enabled);
  if(!user)throw Error('请刷新用户列表');
  const p=(await api('admin/ca-lifecycle')).state?.onboarding;
  if(!p)throw Error('通用安装包未就绪，请检查 CA 签名公钥、工作台地址和 CA 告警');
  const t=workspace?.t||((zh,en)=>zh);
  const notice=t(`你好，${user.username}！你的企业办公账号已开通，初始密码由 IT 另行提供。
1. 连接公司网络或 VPN，打开 http://${p.address}/ 下载 Windows 安装包。此页不输入密码。
2. 在下载目录打开 PowerShell，执行 Get-FileHash .\\TrustForge-Setup.exe -Algorithm SHA256 核对文件。无法核对或不一致请联系 IT。
${p.sha256}
3. 双击 TrustForge-Setup.exe，按提示授权。打开 ${p.portal}/ 用账号 ${user.username} 登录。出现证书警告请停止。
4. 在「企业终端」生成设备配对码，粘贴回安装窗口。请将电脑名和设备编号私发给 IT 审批，不要发送密码或配对码。
日常办公请收藏 ${p.portal}/`,
`Welcome, ${user.username}. IT will provide your password separately.
1. Connect to the company network or VPN. Download Windows Setup at http://${p.address}/ without entering credentials.
2. Verify SHA-256 before running. If unsure or different, contact IT.
${p.sha256}
3. Run TrustForge-Setup.exe. Sign in at ${p.portal}/ as ${user.username}. Stop on certificate warnings.
4. Under Enterprise endpoint generate a pairing code and paste it into Setup. Send IT your computer name and device ID privately for approval. Never share your code or password.`);
  modal(t('入职通知','Onboarding'),'<p>'+t('未发送。请复制后通过可信渠道私发给本人。','Not sent. Copy and send privately via a trusted channel.')+'</p><textarea readonly id="copyText" rows="12" style="width:100%">'+esc(notice)+'</textarea>'+btn('copyOnboard',t('复制通知','Copy notice'),'','primary'));
  return;
 }
 if(a==='employeeSetup')return saveFile(await api('workspace/installer','POST',{}),'TrustForge-Setup.exe');
 if(a==='accept'||a==='reject'){
  const app=lifecycle.waiting.find(d=>d.id===id);
  return modal(a==='accept'?'批准办公电脑':'拒绝接入','<p>'+esc(app.user)+' · '+esc(app.name)+'</p><p>请核对电脑显示的设备编号 '+esc(id.slice(0,12))+'。批准后设备纳入 CA 分发范围。</p>','确认',async()=>{
   await api('admin/ca-lifecycle','POST',{action:a,value:id});return '已处理';
  });
 }
 if(a==='withdrawPolicy')return modal('撤回分流策略','<p>所有已启用集中管理的办公电脑下次联网时将移除本平台管理的分流规则。</p>','撤回',async()=>{
  await api('admin/ca-lifecycle','POST',{action:'withdraw',value:''});return '撤回已发布';
 });
 if(a==='publishPolicy'){
  const p=lifecycle.policy||{};
  const vendors=[['OpenVPN','interface','cidr'],['深信服 SSL VPN','sangforInterface','sangforCIDR'],['华为 VPN','huaweiInterface','huaweiCIDR']];
  return modal('统一下发 VPN 策略',
   select('mode','DNS 管理模式',policyModes,policyMode(p))+
   '<p>自动识别优先使用能正确解析工作台的系统 DNS。VPN 原生接管只监测。TrustForge 接管先验证隧道 DNS，遇到已有冲突规则时暂停。</p>'+
   field('domain','企业域名',p.domain||location.hostname.split('.').slice(1).join('.'))+
   field('portalIP','工作台 IPv4',p.portalIP)+field('primary','主 DNS',p.primary)+field('secondary','备用 DNS（可选）',p.secondary,'text','')+
   '<p>网卡和地址池均可填 auto。指定网卡全名时请填写实际 CIDR。两项同时留空可停用该厂商。</p>'+
   vendors.map(([name,i,c])=>'<fieldset><legend>'+name+'</legend>'+field(i,'网卡',p[i]??'auto','text','maxlength="128"')+field(c,'地址池',p[c]??'auto','text','maxlength="18"')+'</fieldset>').join('')+
   '<p>仅用于已启用集中管理的终端。请先升级客户端至 v0.3.3，旧版收到新模式会撤回分流。</p>','发布策略',async d=>{
    for(const [,i,c] of vendors){d[i]=d[i].trim();d[c]=d[c].trim()}
    const result=await api('admin/ca-lifecycle','POST',{action:'policy',value:JSON.stringify(d)});
    return '已发布策略 v'+result.revision;
   });
 }
 if(a==='diagnoseEndpoint'){
  await api('admin/ca-lifecycle','POST',{action:'diagnose',value:id});return load();
 }
 if(a==='networkPolicy'){
  const profiles=[['OpenVPN','interface','cidr','openvpnNative'],['深信服 SSL VPN','sangforInterface','sangforCIDR','sangforNative'],['华为防火墙 VPN','huaweiInterface','huaweiCIDR','huaweiNative']];
  return modal('导出 VPN 分流策略',
   field('domain','企业域名后缀',location.hostname.split('.').slice(1).join('.'))+
   field('portalIP','当前工作台域名的预期 IPv4')+field('primary','主 DNS IPv4')+field('secondary','备用 DNS IPv4（可选）','','text','')+
   profiles.map(([name,i,c,n])=>'<fieldset><legend>'+name+'</legend>'+field(i,'网卡全名','','text','')+field(c,'VPN 地址池（CIDR）','','text','')+select(n,'DNS 管理',{native:'仅诊断，保留网关配置',split:'启用企业分流'},'native')+'</fieldset>').join('')+
   '<p>至少填写一组网卡与地址池。多条隧道同时匹配时暂停接管。请由终端管理员核对后安装 network.json。</p>','下载策略',async d=>{
    const ip=s=>s.split('.').length===4&&s.split('.').every(x=>String(Number(x))===x&&/^\d+$/.test(x)&&Number(x)<256);
    let count=0;
    for(const [name,i,c,n] of profiles){
     d[i]=d[i].trim();d[c]=d[c].trim();
     if(!d[i]&&!d[c]){delete d[n];continue}
     const [addr,bits,...rest]=d[c].split('/');
     if(!d[i]||!ip(addr)||!bits||rest.length||!/^\d+$/.test(bits)||+bits<8||+bits>32||addr.split('.').reduce((v,x)=>v*256+Number(x),0)%2**(32-Number(bits)))throw Error(name+' 请填写完整网卡名和规范网段');
     d[n]=d[n]==='native';count++;
    }
    if(!count||![d.portalIP,d.primary].every(ip)||(d.secondary&&!ip(d.secondary))||d.primary===d.secondary||!d.domain.includes('.')||!location.hostname.endsWith('.'+d.domain))throw Error('请核对 VPN、域名与 DNS 地址');
    saveFile(new Blob([JSON.stringify(d,null,2)],{type:'application/json'}),'network.json');
    return '已导出，请由终端管理员安装';
   });
 }
 if(a==='caDownload')return saveFile(await api('admin/ca-client/'+id),id);
 if(a==='retireCA')return modal('注销信任设备','<p>确认设备 '+esc(lifecycle.devices.find(d=>d.id===id).name)+' 已退役。第二名管理员确认后凭据作废，终端上的证书将保留。</p>','确认注销',async()=>{
  const r=await api('admin/ca-lifecycle','POST',{action:'retire',value:id});
  return r.queued?'设备已注销':'等待另一名管理员通过同一设备的注销按钮复核';
 });
 if(a==='rotation'){
  if(id==='enroll')return modal('登记设备',field('name','唯一设备名')+'<p>将下载含专属凭据的 config.json。请安全传输，只用于该设备。</p>','登记并下载',async d=>{
   const {token,pin,minimum}=await api('admin/ca-lifecycle','POST',{action:'enroll',value:d.name.trim()});
   saveFile(new Blob([JSON.stringify({portal:location.origin,token,pin,minimum})],{type:'application/json'}),'config.json');
   return '已登记，请核对离线公钥并安装客户端';
  });
  const request=id==='request',activate=id.startsWith('activate-');
  return modal(request?'生成离线签名请求':activate?'审批切换签发链':'审批分发根证书',
   request?'<p>只生成中间密钥和请求，不会改变当前信任链。</p>':
    '<p>请与离线签名机逐项比对。第二人确认后自动执行。'+(activate?'请先确认未纳管设备也已更新，切换期间签发会短暂中断。':'设备将把新根加入系统信任库。')+'</p><p>根 SHA-256</p><code class="wrap">'+esc(lifecycle.state.candidate)+'</code><p>签名包 SHA-256</p><code class="wrap">'+esc(lifecycle.state.digest)+'</code>',
   '确认',async()=>{
    const result=await api('admin/ca-lifecycle','POST',{action:request?'request':'approve',value:id});
    return result.queued?'已排队，请在巡检后刷新':'已记录，请另一名平台管理员复核';
   });
 }
 if(workspace&&(a==='password'||a==='authorize'))return workspace.authorize(a==='password');
 if(workspace&&page==='audit'&&a==='exportAudit')return saveFile(new Blob([JSON.stringify(activity,null,2)],{type:'application/json'}),'trustforge-audit.json');
 if(a==='dr'){
  const warning=['backup','nas','daily'].includes(id)?'<p>执行备份时 DNS、管理后台、身份服务和 CA 将短暂停机。请先确认辅助 DNS 和维护窗口。</p>':
   id==='sync'?'<p>将允许已绑定的辅助机通过指定 TSIG 传送主区，并启用变更通知。</p>':'<p>操作由服务器异步执行，请稍后刷新查看结果。</p>';
  const hours=Object.fromEntries(Array.from({length:24},(_,i)=>[String(i).padStart(2,'0'),i+':00']));
  return modal(drLabels[id],warning+(id==='daily'?select('hour','服务器本地时间',hours,'02'):''),'确认提交',async d=>{
   await api('admin/recovery/'+(id==='daily'?'daily-'+d.hour:id),'POST');
   return '已提交，请稍后刷新检查执行结果';
  });
 }
 const s=services.find(v=>v.id===id),c=certs.find(v=>v.serviceId===id),u=users.rows?.find(v=>v.id===id);
 const path='services/'+id;
 if(a==='batchArchive'){
  const candidates=currentServices().filter(s=>['missing','mismatch','ok'].includes(resource(s.id)?.status)&&!resource(s.id).busy);
  if(!candidates.length)return toast('没有可归档的独立服务');
  return modal('批量归档',candidates.map(s=>'<label><input type="checkbox" name="'+esc(s.id)+'">'+nameOf(s)+'</label>').join('')+
   '<p>将逐项停止签发与自动续期，保留 DNS 和证书。失败项可在刷新后重试。</p>'+field('confirm','输入 ARCHIVE 确认'),'归档所选服务',async d=>{
    const selected=candidates.filter(s=>d[s.id]);
    if(!selected.length||d.confirm!=='ARCHIVE')throw Error('请选择服务并输入 ARCHIVE');
    const failed=[];
    for(const s of selected){
     try{await api('admin/services/lifecycle','POST',{id:s.id,confirm:s.name,updatedAt:s.updatedAt,action:'archive',expected:resource(s.id).value});health.delete(s.id)}
     catch{failed.push(s.name)}
    }
    return '已归档 '+(selected.length-failed.length)+' 项'+(failed.length?'，未完成：'+failed.join('、'):'');
   });
 }
 if(a==='primaryMove'){
  const hosts=resourceScan.platform;
  if(!model.dnsServers.length||!hosts.length)throw Error('尚未识别到本机内网地址或主区域');
  return modal('迁移平台 IP',table('核心 A 记录','域名|当前解析',hosts.map(h=>row(esc(h.name),esc(h.addresses.join(', ')||'缺失'))))+
   select('address','已绑定的本机新地址',Object.fromEntries(model.dnsServers.map(v=>[v,v])),model.dnsServers[0])+
   field('confirm','输入原 IPv4 确认迁移')+'<p>同时同步终端策略中引用的原 IP。请先保留新旧地址，核对管理网段。操作不改网卡、VPN 网关或外部 DNS。切换后重新验证登录。</p>',
   '迁移核心解析',async d=>(await api('admin/services/lifecycle','POST',{...d,action:'primary'})).message);
 }
 if(a.startsWith('life-'))return lifecycleDialog(a.slice(5),s,resource(id));
 if(a==='newZone')return modal('新增域名区域',
  field('zone','内网主域名','','text','required maxlength="253" placeholder="例如 corp.internal"')+
  '<p>创建独立的主区域，授权平台管理记录及证书验证。已有区域只尝试接入，不覆盖原权限。请确认该域名由你管理，避免遮蔽现有解析。</p>'+
  '<p>不会更改当前后台和登录地址。创建后请继续添加 A 记录。</p>','创建并接入',async d=>{
   const added=await api('admin/dns/zones','POST',{zone:d.zone.trim()});
   zone=added.zone;return (added.existing?'已接入 ':'已创建 ')+zone;
  });
 if(a==='inspect')return inspectAll(id);
 if(a==='report')return modal('检查详情 · '+s.name,reportHtml(health.get(id)));
 if(a==='repair'){
  const r=health.get(id),plan=r.repair;
  return modal('修复确认 · '+s.name,nameOf(s)+
   (plan.policy?'<p>启用自动续期，并将提前时间设为 30 天，覆盖原有提前量。</p>':'')+
   (plan.issue?'<p>申请新证书并部署到该服务，将重载目标服务。任务结束后请重新检查各端口。</p>':'')+
   '<p>不会修改 DNS、网络或告警接收端。</p>','确认修复',async()=>{
    const result=await api(path+'/health/repair','POST',plan);
    health.delete(id);
    if(result.jobId){page='jobs';return '已提交修复任务 '+result.jobId}
    await inspectAll(id);return '策略已更新，已重新检查';
   });
 }
 if(a==='go'){page=id;$('aside').classList.remove('open');window.scrollTo(0,0);return load()}
 if(a==='create')return serviceForm();
 if(a==='httpsCheck')return verifyForm(id);
 if(a==='enroll'||a==='dnsSetup')return enrollForm(a==='dnsSetup');
 if(a==='connect'){
  toast('正在连接目标服务器…');const r=await api(path+'/connection-test','POST');
  return toast(r.success?'SSH 和部署配置检查通过':r.error||'连接失败');
 }
 if(a==='settings'||a==='edit'){
  const edit=a==='edit';
  const details=edit?'<p>'+esc(s.host)+':'+esc(s.port)+' · '+esc(s.sans.join(' · '))+'</p>'+
   field('name','服务名称',s.name,'text','required maxlength="128"')+
   '<div class="grid">'+field('owner','负责人',s.owner,'text','required maxlength="256"')+
   field('environment','所属环境',s.environment,'text','required maxlength="64"')+'</div>':nameOf(s);
  return modal(edit?'编辑服务':'调整续期策略',details+select('enabled','服务',{yes:'启用',no:'停用'},s.enabled?'yes':'no')+
  select('renew','自动续期',{yes:'开启',no:'关闭'},s.renewalEnabled?'yes':'no')+field('lead','到期前多久开始续期（分钟）',minutes(s),'number','required min="1" max="525600"')+'<p>提前时间应小于证书寿命。停用服务将阻止新申请和自动续期，已运行的任务不会中止。</p>','保存',async d=>{
   const changes={enabled:d.enabled==='yes',renewalEnabled:d.renew==='yes',leadMinutes:+d.lead,updatedAt:s.updatedAt};
   if(edit){
    for(const k of ['name','owner','environment']){
     if(!d[k].trim())throw Error('服务名称、负责人和所属环境不能为空');
     changes[k]=d[k].trim();
    }
   }
   await api(path+'/settings','PUT',changes);
   health.delete(id);
   return edit?'服务已更新':'续期策略已更新';
  });
 }
 if(a==='config'){
  const file=id.replaceAll('-','')+'.json';
  const json=JSON.stringify(s,['certificatePath','chainPath','privateKeyPath','fileOwner','fileGroup','fileMode','remoteHelperId','reloadActionId','healthCheckId'],2);
  return modal('部署配置',nameOf(s)+'<p>在目标服务器上将文件保存为以下路径，由 root 持有，权限 0600。</p><pre>/etc/trustforge/services/'+file+'</pre><pre>'+esc(json)+'</pre>','下载配置',()=>{
   saveFile(new Blob([json]),file);return '已生成部署配置';
  });
 }
 if(a==='issue'){
  const list=services.filter(x=>x.enabled);if(!list.length)return toast('请先登记并启用服务');
  const key=crypto.randomUUID();
  return modal('申请并部署证书',select('service','目标服务',Object.fromEntries(list.map(x=>[x.id,x.name+' · '+x.sans.join(', ')])),id)+
   '<p>申请通过后将替换目标服务当前使用的证书并执行重载。私钥在目标服务器生成并保留。</p>','确认申请',async d=>{
    await api('services/'+d.service+'/certificate-jobs','POST',null,key);page='jobs';return '签发任务已提交';
   });
 }
 if(a==='details')return modal('当前证书',nameOf(s)+'<pre>部署时间　'+date(c.activatedAt)+'\n到期时间　'+date(c.certificateNotAfter)+'\nSHA-256\n'+esc(c.fingerprint)+'</pre>'+tag(...certStatus(c)));
 if(a==='download')return modal('下载公开证书',select('type','PEM 文件',{leaf:'仅服务器证书',fullchain:'完整证书链'})+'<p>下载内容不包含私钥。</p>','下载',async d=>{
  saveFile(await api('certificate-jobs/'+id+'/pem?chain='+(d.type==='fullchain')),id+'-'+d.type+'.pem');return '下载已开始';
 });
 if(a==='revoke'){
  const key=crypto.randomUUID();
  return modal('吊销当前证书',nameOf(s)+'<pre>'+esc(c.fingerprint)+'</pre><p class="danger">吊销不可撤销，可能导致 HTTPS 访问中断。自动续期设置将保留。</p>'+
   select('reason','吊销原因',{KeyCompromise:'私钥泄露',Superseded:'已被替换',CessationOfOperation:'停止使用',AffiliationChanged:'归属变更',Unspecified:'其他'},'Unspecified')+field('confirm','请输入服务名称确认'),'确认吊销',async d=>{
    if(d.confirm!==s.name)throw Error('服务名称不匹配');
    const r=await api(path+'/revocations','POST',{reason:d.reason,expectedJobId:c.jobId},key);
    return r.revocation.state==='Revoked'?'证书已吊销':'吊销处理中，请稍后刷新';
   });
 }
 if(['add','update','delete'].includes(a)){
  const r=records[+id]||{},add=a==='add',del=a==='delete';
  const linked=del&&['A','AAAA','CNAME'].includes(r.type)?currentServices().filter(t=>t.sans.some(n=>n.toLowerCase().replace(/\.$/,'')===r.name.toLowerCase().replace(/\.$/,''))):[];
  if(linked.length===1&&r.type==='A'){
   const scan=await api('admin/services/lifecycle');
   const item=scan.rows.find(x=>x.id===linked[0].id);
   if(item?.status==='ok'&&item.value===r.value&&item.zone===zone)return lifecycleDialog('detach',linked[0],item);
  }
  const host=add?'':r.name===zone?'@':r.name.slice(0,-zone.length-1);
  return modal(({add:'新增',update:'编辑',delete:'删除'})[a]+' DNS 记录','<p>区域　'+esc(zone)+'</p>'+
   (add?field('host','主机记录（根域名填 @）')+select('type','类型',{A:'A',AAAA:'AAAA',CNAME:'CNAME',TXT:'TXT'}):'<h3>'+esc(r.name)+' · '+esc(r.type)+'</h3>')+
   (del?'<pre>'+esc(r.value)+'</pre><p class="danger">删除后该记录将不再提供解析。</p>'+(linked.length?'<p>仅删除解析，以下服务仍会保留原续期策略。多记录、共享或地址不符时请人工核对。</p>'+linked.map(nameOf).join(''):''):field('value','记录值',r.value)+field('ttl','TTL（秒）',r.ttl??300,'number','required min="1"')),
   del?'确认删除':'保存',async d=>{
    const h=(d.host||host).trim().toLowerCase().replace(/\.$/,'');
    if(add&&(h===zone||h.endsWith('.'+zone)))throw Error('请只填写主机名，如 nas；根域名请填 @');
    await api('admin/dns','POST',{zone,name:add?(h==='@'?zone:h+'.'+zone):r.name,type:d.type||r.type,value:d.value??r.value,previous:r.value,ttl:+(d.ttl||r.ttl),action:a});return 'DNS 记录已更新';
   });
 }
 if(a==='next'||a==='prev'){offset+=a==='next'?20:-20;return load()}
 if(a==='team')return modal('新增用户组',field('name','组名（文字、数字、短横线、下划线）','','text','required maxlength="48"'),'创建',async d=>{
  await api('admin/groups','POST',d);return '用户组已创建，尚未授权';
 });
 if(a==='member'){
  const choices=Object.fromEntries(users.teams.map(t=>[t.id,(u.groups.includes(t.id)?'移出':'加入')+' · '+teamName(t)+'（'+(t.apps.map(k=>applications[k]).join('、')||'暂无应用')+'）']));
  return modal('调整用户组 · '+u.username,select('groupId','组成员操作',choices,'')+'<p>移出时会注销该用户的 Keycloak 会话。</p>','确认',async d=>{
   await api('admin/users/'+id+'/membership','PUT',{groupId:d.groupId,grant:!u.groups.includes(d.groupId)});return '用户组已更新';
  });
 }
 if(a==='appgrant'){
  const t=users.teams.find(t=>t.id===id);
  const choices=Object.fromEntries(Object.entries(applications).map(([k,v])=>[k,(t.apps.includes(k)?'撤销':'允许')+' · '+v]));
  return modal('应用授权 · '+teamName(t),select('app','应用登录权限',choices,'')+'<p>变更影响组内所有成员。授权邮箱前请核对成员与邮箱归属。撤销后请检查其他组和已有会话。</p>','确认',async d=>{
   await api('admin/groups/'+id+'/access','PUT',{app:d.app,grant:!t.apps.includes(d.app)});return '组授权已更新';
  });
 }
 if(a==='newuser')return modal('新增 Keycloak 用户',field('username','用户名')+field('email','内网邮箱','','email')+field('password','密码（至少 12 位）','','password','required minlength="12" autocomplete="new-password"')+select('role','平台角色',{none:'不授予平台权限',...roles},'none'),'创建',async d=>{await api('admin/users','POST',d);offset=0;query='';return '用户已创建'});
 if(a==='grant'||a==='toggle'){
  const grant=a==='grant';
  return modal(grant?'调整角色':u.enabled?'停用用户':'启用用户','<strong>'+esc(u.username)+'</strong>'+(grant?select('role','选择操作',Object.fromEntries(Object.entries(roles).map(([key,title])=>[key,(u.roles.includes(key)?'移除':'授予')+' · '+title])),'Auditor'):'<p>已签发的访问令牌在到期前仍可能有效。</p>'),'确认',async d=>{
   await api('admin/users/'+id,'PUT',grant?{role:d.role,grant:!u.roles.includes(d.role)}:{enabled:!u.enabled});return '账号权限已更新';
  });
 }
}
$('dialog').onclick=async e=>{
 if(e.target.closest('[data-action="copyOnboard"]')){
  e.stopPropagation();await act('copyOnboard');
 }
};
$('#app').onclick=async e=>{
 const b=e.target.closest('[data-action]');if(!b)return;
 b.disabled=true;
 try{await act(b.dataset.action,b.dataset.id)}
 catch(err){toast(err.message)}
 finally{b.disabled=false}
};
