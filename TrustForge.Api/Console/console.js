'use strict';
// Resolve labels at render time so changing the workspace language also updates dialogs.
const ui=(zh,en)=>globalThis.TFWorkspace?.t(zh,en)??zh;
const $ = s => document.querySelector(s);
const esc = x => String(x ?? '').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const roles={
 get SuperAdmin(){return ui('超级管理员','Super admin')},
 get ApplicationAdmin(){return ui('应用管理员','Application admin')},
 get Employee(){return ui('普通员工','Employee')},
 get MailboxAdmin(){return ui('邮箱管理','Mail admin')},
 get DnsAdmin(){return ui('DNS 记录管理','DNS records')},
 get CloudAdmin(){return ui('Nextcloud 登录授权','Nextcloud access')},
 get Inheritance(){return ui('跨应用继承','Cross-app access')},
 get PlatformAdmin(){return ui('平台管理员','Platform administrator')},
 get CertificateOperator(){return ui('证书操作员','Certificate operator')},
 get Auditor(){return ui('审计员','Auditor')}
};
const pages={
 home:['工作台',()=>ui('查看证书有效期与最近的签发任务','Review certificate validity and recent issuance jobs'),'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z'],
 cert:['证书管理',()=>ui('申请和部署证书，下载公开证书或完整证书链','Request and deploy certificates, or download a public certificate or full chain'),'M5 20H3V3h18v17h-2M7 7h10M8 11h8M9 16a3 3 0 1 0 6 0 3 3 0 1 0-6 0M10 19v4l2-1 2 1v-4'],
 ca:['CA 管理中心',()=>ui('检查内网签发服务、证书链和下载门户','Check the issuing service, trust chain and download portal'),'M12 2L3 6v6q0 6 9 10 9-4 9-10V6zM8 12l3 3 5-6'],
 health:['证书健康检查',()=>ui('核对在线证书、自动续期、失败重试与告警投递','Check live certificates, renewal, retries and alert delivery'),'M2 12h5l3-8 4 16 3-8h5'],
 renew:['自动续期',()=>ui('按服务设置到期前的提前量，关闭后仍可手动申请','Set how early to renew each service. Manual requests remain available when automatic renewal is off.'),'M3 11a9 9 0 0 1 16-5l2 3M21 4v5h-5M21 13a9 9 0 0 1-16 5l-2-3M3 20v-5h5'],
 jobs:['签发任务',()=>ui('最近 80 条手动申请与自动续期任务','Latest 80 manual and automatic certificate jobs'),'M7 5H4v16h16V5h-3M8 3h8v4H8zM8 11h8M8 16h6'],
 dns:['DNS 管理',()=>ui('管理授权区域的 A、AAAA、CNAME、MX 和 TXT 记录','Manage A, AAAA, CNAME, MX and TXT records in authorized zones'),'M2 12a10 10 0 1 0 20 0 10 10 0 1 0-20 0M2 12h20M12 2q-9 10 0 20 9-10 0-20'],
 endpoints:['终端管理中心',()=>ui('管理 Windows 与 Linux 设备，查看 VPN 分流和内网连通性','Manage Windows and Linux devices, VPN split DNS and intranet connectivity'),'M3 4h18v12H3zM12 16v4M7 20h10'],
 databases:['数据库管理中心',()=>ui('本机 PostgreSQL 17 · 每分钟采集，刷新查看最新状态','Local PostgreSQL 17 · Samples every minute, refresh for latest'),'M4 6a8 3 0 1 0 16 0a8 3 0 1 0-16 0v12a8 3 0 0 0 16 0V6M4 12a8 3 0 0 0 16 0'],
 recovery:['备份与灾难恢复',()=>ui('加密备份、NAS 维护窗口与辅助 DNS','Encrypted backups, NAS maintenance windows and secondary DNS'),'M12 3a9 9 0 1 1-9 9M3 4v8h8M12 8v5l3 2'],
 server:['服务器管理',()=>ui('管理 SSH 部署目标与服务，检查连接和部署配置','Manage SSH targets, connectivity and deployment settings'),'M3 3h18v7H3zM3 14h18v7H3zM7 6h1M7 17h1'],
 mailsecurity:['邮件安全管理中心',()=>ui('DNS 策略、公钥与服务证书','DNS policies, public keys and service certificates'),'M12 2 3 6v6q0 6 9 10 9-4 9-10V6z M8 12l3 3 5-6'],
 mailboxes:['企业邮箱管理',()=>ui('管理 Mailnora 邮箱、容量和登录权限','Manage Mailnora mailboxes, storage and sign-in'),'M3 5h18v14H3zM3 6l9 7 9-7'],
 permissions:['统一权限中心',()=>ui('双人复核、跨应用授权和密码重置','Dual approval, cross-app permissions and password reset'),'M12 2l9 4v6q0 6-9 10-9-4-9-10V6zM8 12l3 3 5-6'],
 cloud:['云盘登录授权',()=>ui('管理 Nextcloud 专用登录组','Manage Nextcloud sign-in group'),'M5 18a4 4 0 0 1 0-8 7 7 0 0 1 14 0 4 4 0 0 1 0 8z'],
 users:['统一身份管理',()=>ui('管理 Keycloak 用户、用户组和应用访问权限','Manage Keycloak users, groups and application access'),'M5 8a4 4 0 1 0 8 0 4 4 0 1 0-8 0M2 21v-2q0-5 7-5t7 5v2M16 4q6 4 0 8M18 15q4 1 4 6']
};
const states={
 get Queued(){return ui('排队中','Queued')},
 get Connecting(){return ui('连接中','Connecting')},
 get GeneratingCsr(){return ui('生成请求','Generating CSR')},
 get CreatingOrder(){return ui('创建订单','Creating order')},
 get AwaitingChallenge(){return ui('验证域名','Validating domain')},
 get Signing(){return ui('签发中','Signing')},
 get Staging(){return ui('准备部署','Staging')},
 get Activating(){return ui('启用中','Activating')},
 get Verifying(){return ui('验证中','Verifying')},
 get Succeeded(){return ui('已完成','Completed')},
 get Failed(){return ui('失败','Failed')},
 get FailedRolledBack(){return ui('已回滚','Rolled back')},
 get RollbackFailed(){return ui('回滚失败','Rollback failed')},
 get Cancelled(){return ui('已取消','Cancelled')}
};
let session,refreshing,model,services=[],certs=[],jobs=[],admin,operator,page='home',zone='',records=[],users=[],offset=0,query='',epoch=0,poll,timer;
const secureSession=location.protocol==='https:';
const workspace=globalThis.TFWorkspace;
let member,activity,dnsStats;
if(workspace)Object.assign(pages,{
 desk:['工作台',()=>'','M3 10 12 3l9 7v11h-6v-7H9v7H3z'],profile:['个人中心',()=>'','M16 8a4 4 0 1 1-8 0 4 4 0 0 1 8 0M4 21a8 7 0 0 1 16 0'],
 alerts:['告警中心',()=>ui('最近 100 条证书告警与投递记录','Latest 100 certificate alerts and delivery attempts'),'M6 9a6 6 0 0 1 12 0v5l2 3H4l2-3zM10 20h4'],
 audit:['操作审计',()=>ui('最近的证书任务、部署版本和吊销记录','Recent certificate jobs, deployments and revocations'),'M14 3H4v18h9M8 8h7M8 12h4M20 16a4 4 0 1 1-8 0 4 4 0 1 1 8 0m-1 3 4 4'],
 cloud:['',()=>'','M6 18a5 5 0 0 1-1-10A7 7 0 0 1 19 10a4 4 0 0 1-1 8z'],
 mail:['',()=>'','M2 5h20v14H2zM2 5l10 8 10-8']
});
let ca,lifecycle;
let health=new Map(),scan=0,scanning=false,recovery={},dbReport;
const icon=k=>'<svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="'+pages[k][2]+'"/></svg>';
const btn=(a,label,id='',style='link')=>'<button type="button" class="'+style+'" data-action="'+a+'" data-id="'+esc(id)+'">'+esc(label)+'</button>';
const tag=(label,tone='')=>'<span class="tag '+tone+'">'+esc(label)+'</span>';
const date=x=>x?new Date(x).toLocaleString(ui('zh-CN','en-US'),{hour12:false}):'—';
const policyModes={
 get auto(){return ui('自动识别','Automatic')},
 get native(){return ui('VPN 原生接管','VPN managed')},
 get managed(){return ui('TrustForge 接管','TrustForge managed')}
};
const policyMode=p=>p.mode||(p.openVPNNative===undefined?'auto':p.openVPNNative?'native':'managed');
const field=(key,label,value='',type='text',attrs='required')=>'<label>'+label+'<input name="'+key+'" type="'+type+'" value="'+esc(value)+'" '+attrs+'></label>';
const select=(key,label,options,current)=>'<label>'+label+'<select required name="'+key+'">'+Object.entries(options).map(([v,t])=>'<option value="'+esc(v)+'" '+(v===current?'selected':'')+'>'+esc(t)+'</option>').join('')+'</select></label>';
const table=(title,head,rows,tools='',empty=ui('暂无数据','No data'))=>'<section class="panel"><div class="bar"><h2>'+esc(title)+'</h2>'+tools+'</div><div class="scroll"><table><thead><tr>'+head.split('|').map(h=>'<th>'+h+'</th>').join('')+'</tr></thead><tbody>'+rows.join('')+'</tbody></table></div>'+(!rows.length?'<div class="empty">'+esc(empty)+'</div>':'')+'</section>';
const row=(...cells)=>'<tr>'+cells.map(c=>'<td class="wrap">'+c+'</td>').join('')+'</tr>';
let resourceScan=null;
const archived=id=>model?.inventory?.archives?.find(x=>x.id===id);
const currentServices=()=>services.filter(s=>!archived(s.id));
let showRetiredCertificates=false;
const certificateServices=()=>services.filter(s=>showRetiredCertificates||!archived(s.id)?.retired);
const stateLabels={
 get ok(){return ui('解析匹配','DNS matches')},
 get missing(){return ui('解析缺失','Missing record')},
 get mismatch(){return ui('地址不一致','Address mismatch')},
 get complex(){return ui('多记录或受保护','Multiple records or protected')},
 get shared(){return ui('共享或多域名','Shared or multiple domains')},
 get manual(){return ui('需人工核对','Review required')},
 get core(){return ui('平台服务','Platform service')}
};
const operations={
 get realign(){return ui('按登记地址修复','Use registered address')},
 get repair(){return ui('修复解析','Repair DNS')},
 get move(){return ui('变更 IP','Change IP')},
 get archive(){return ui('归档并保留解析','Archive and keep DNS')},
 get detach(){return ui('归档并删除解析','Archive and delete DNS')},
 get restore(){return ui('恢复服务','Restore service')},
 get retire(){return ui('永久退役','Retire permanently')},
 get primary(){return ui('平台 IP 迁移','Migrate platform IP')}
};
const resource=id=>resourceScan?.rows.find(x=>x.id===id);
const nameOf=s=>'<strong>'+esc(s.name)+'</strong><small>'+esc(s.sans.join(' · '))+'</small>';
function toast(text){clearTimeout(timer);$('#toast').textContent=text;$('#toast').hidden=false;timer=setTimeout(()=>$('#toast').hidden=true,5000)}
let openPages=[],tabOwner='';
const expandedGroups=new Set();
function reset(){
 openPages=[];tabOwner='';expandedGroups.clear();
 try{sessionStorage.removeItem('trustforge.tabs')}catch{}
 member=activity=dnsStats=null;admin=operator=false;
 scan++;scanning=false;health.clear();refreshing=null;
 try{sessionStorage.removeItem('trustforge.page')}catch{}
 epoch++;clearTimeout(poll);session=null;model=null;services=[];jobs=[];certs=[];records=[];users=[];mailboxes=null;page='home';zone='';query='';offset=0;
 $('dialog').close();$('#fields').replaceChildren();$('#content').replaceChildren();$('#app').hidden=true;$('#login').hidden=false;
}
async function login(body){
 if(workspace)body={...body,portal:true};
 const r=await fetch('/api/v1/session'+(secureSession?'/browser':''),{method:'POST',headers:{'Content-Type':'application/json','X-TrustForge-Console':'1'},body:JSON.stringify(body)});
 if(body.restore&&(r.status===204||r.status===401))return null;
 if(!r.ok)throw Error(r.status===401?ui('账号或密码错误，或登录已过期','Invalid credentials or expired session'):r.status===429?ui('登录过于频繁，请稍后再试','Too many attempts. Try again later.'):ui('本地身份服务连接失败','Cannot connect to the identity service'));
 if(body.logout)return;
 const t=await r.json();return {...t,sso:t.sso??!!body.sso,until:Date.now()+1000*(t.seconds-30)};
}
async function api(path,method='GET',data,key){
 if(!session)throw Error(ui('请先登录','Sign in first'));
 const current=session;
 if(current.until<Date.now()){
  refreshing??=login(secureSession?{restore:true}:{refreshToken:current.refresh,sso:current.sso}).finally(()=>refreshing=null);
  try{const t=await refreshing;if(!t||t.generation!==current.generation)throw Error(ui('会话已变更，请重新登录','Session changed. Sign in again.'));if(session===current)session=t}
  catch(e){if(session===current)reset();throw e}
 }
 const token=session?.access;
 if(!token)throw Error(ui('登录已过期','Session expired'));
 const headers={Authorization:'Bearer '+token};
 if(data)headers['Content-Type']='application/json';
 if(key)headers['Idempotency-Key']=key;
 const r=await fetch('/api/v1/'+path,{method,headers,body:data?JSON.stringify(data):undefined,cache:'no-store'});
 if(token!==session?.access)throw Error(ui('登录状态已变更','Sign-in state changed'));
 if(r.status===401){reset();throw Error(ui('登录已过期，请重新登录','Session expired. Sign in again.'))}
 if(!r.ok){
  const p=await r.json().catch(()=>({}));
  throw Error(({service_job_active:ui('该服务已有任务正在执行','A job is already running for this service'),no_active_certificate:ui('没有可吊销的证书','No certificate to revoke'),certificate_fingerprint_mismatch:ui('当前证书与所选证书不一致，请刷新后重试','Certificate changed. Refresh and try again.'),service_disabled:ui('该服务已停用','Service disabled'),certificate_material_missing:ui('找不到已签发的证书文件','Issued certificate file missing')})[p.error]||p.error||p.detail||
   (p.errors&&Object.values(p.errors).flat().join(' '))||({403:ui('当前账号没有操作权限','Permission denied'),404:ui('未找到对应资源','Resource not found'),409:ui('资源状态已改变，请刷新','Resource changed. Refresh the page.')})[r.status]||ui('请求失败 ','Request failed ')+r.status);
 }
 if(r.status===204)return;
 // Older mailbox sync endpoints acknowledge the request with an empty 202.
 if(r.status===202&&path==='admin/mailboxes/sync'){
  const body=await r.text();
  if(!body.trim())return;
  try{return JSON.parse(body)}catch{throw Error(ui('同步响应格式异常，请刷新查看同步状态','Invalid sync response. Refresh to check sync status.'))}
 }
 return path==='workspace/installer'||path.includes('/pem?')||path.startsWith('admin/ca-client/')?r.blob():r.json();
}
$('#signin').onsubmit=async e=>{
 e.preventDefault();const f=e.target;f.querySelector('button').disabled=true;f.querySelector('output').textContent='';
 try{session=await login(Object.fromEntries(new FormData(f)));f.dataset.user=f.elements.username.value;f.reset();await load()}
 catch(err){reset();f.querySelector('output').textContent=err.message}
 finally{f.querySelector('button').disabled=false}
};
$('#logout').onclick=async()=>{
 if(workspace)return workspace.logout().catch(()=>toast(ui('请确认身份服务已退出','Confirm that you signed out of the identity provider')));
 const {refresh:refreshToken,sso}=session;reset();
 try{await login({refreshToken,sso,logout:true})}catch{$('#signin output').textContent=ui('无法确认服务器已退出，请关闭浏览器并检查连接','Sign-out could not be verified. Close the browser and check connectivity.')}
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
   fail(ui('单点登录请使用 ','For single sign-on use ')+redirect);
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
   }catch{fail(ui('无法启动单点登录，请允许浏览器使用会话存储','Allow session storage to start single sign-on'))}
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
  if(callback){reset();fail(ui('单点登录失败，请检查平台角色并重新登录','Single sign-on failed. Check your platform role and sign in again.'))}
 }finally{if(callback)form.querySelector('button').disabled=false}
}
function setupSidebar(){
 const bar=$('aside'),toggle=$('#menu'),wide=matchMedia('(min-width:761px)'),key='trustforge.sidebar.compact';
 const t=workspace?.t||((zh,en)=>zh);
 bar.id='sidebar';
 if(!$('#page-tabs')){
  const header=$('header'),topbar=document.createElement('div');
  topbar.className='workspace-topbar';
  header.before(topbar);
  topbar.append(header);
  header.insertAdjacentHTML('afterend','<div id="page-tabs" role="group"></div>');
 }
 toggle.setAttribute('aria-controls',bar.id);
 toggle.innerHTML='<svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><rect x="2" y="4" width="20" height="16" rx="3"/><path d="M9 4v16M17 9l-3 3 3 3"/></svg>';
 try{bar.classList.toggle('compact',localStorage.getItem(key)==='1')}catch{}
 function sync(){
  const expanded=wide.matches?!bar.classList.contains('compact'):bar.classList.contains('open');
  toggle.setAttribute('aria-expanded',String(expanded));
  toggle.title=expanded?t('收起菜单','Collapse menu'):t('展开菜单','Expand menu');
  toggle.setAttribute('aria-label',toggle.title);
 }
 toggle.onclick=()=>{
  if(wide.matches){
   const compact=bar.classList.toggle('compact');
   try{localStorage.setItem(key,compact?'1':'0')}catch{}
  }else bar.classList.toggle('open');
  sync();
 };
 wide.onchange=()=>{bar.classList.remove('open');sync()};
 bar.addEventListener('keydown',e=>{
  if(e.key==='Escape'&&!wide.matches){bar.classList.remove('open');sync();toggle.focus()}
 });
 sync();
}
function sidebarLink(k,title){
 const label=esc(title);
 return '<button data-action="go" data-id="'+k+'" title="'+label+'" aria-label="'+label+'"'+(page===k?' class="active" aria-current="page"':'')+'>'+icon(k)+'<span>'+label+'</span></button>';
}
async function start(){
 setupSidebar();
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

$('#reload').onclick=()=>load().then(()=>page==='health'&&inspectAll()).catch(e=>toast(e.message));
function pageNavigation(links,groups,title,owner){
 const t=workspace?.t||((zh,en)=>zh);
 const menu=$('nav');
 if(tabOwner!==JSON.stringify([links[0],owner]))expandedGroups.clear();
 let html='',section=false;
 for(const k of links){
  if(groups[k]){
   const folded=!expandedGroups.has(k);
   if(section)html+='</div>';
   section=true;
   html+='<button class="group-toggle" data-action="fold" data-id="'+k+'" aria-controls="group-'+k+'" aria-expanded="'+!folded+'">'+esc(groups[k])+'<svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="m6 9 6 6 6-6"/></svg></button><div id="group-'+k+'">';
  }
  html+=sidebarLink(k,title(k));
 }
 menu.innerHTML=html+(section?'</div>':'');
 const first=links[0];
 const key=JSON.stringify([first,owner]);
 if(tabOwner!==key){
  tabOwner=key;openPages=[];
  try{
   const saved=JSON.parse(sessionStorage.getItem('trustforge.tabs'));
   if(saved?.owner===key&&Array.isArray(saved.pages))openPages=saved.pages;
  }catch{}
 }
 openPages=[...new Set([first,...openPages,page])].filter(k=>links.includes(k));
 try{sessionStorage.setItem('trustforge.tabs',JSON.stringify({owner:key,pages:openPages}))}catch{}
 const tabs=$('#page-tabs');
 tabs.setAttribute('aria-label',t('打开的页面','Open pages'));
 tabs.innerHTML=openPages.map(k=>{
  const name=esc(title(k));
  return '<div class="page-tab'+(k===page?' selected':'')+'"><button data-action="go" data-id="'+k+'"'+
   (k===page?' aria-current="page"':'')+'>'+name+'</button>'+
   (k===first?'':'<button class="tab-close" data-action="closePage" data-id="'+k+'" aria-label="'+t('关闭 ','Close ')+name+'">×</button>')+'</div>';
 }).join('');
 const active=tabs.querySelector('.selected');
 if(active){
  if(active.offsetLeft<tabs.scrollLeft)tabs.scrollLeft=active.offsetLeft;
  else if(active.offsetLeft+active.offsetWidth>tabs.scrollLeft+tabs.clientWidth)
   tabs.scrollLeft=active.offsetLeft+active.offsetWidth-tabs.clientWidth;
 }
}
function nav(){
 const logout=$('#logout');
 logout.title=workspace?.t('退出登录','Sign out')||ui('退出登录','Sign out');
 logout.setAttribute('aria-label',logout.title);
 logout.innerHTML='<svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M10 4H4v16h6M9 12h12m-5-5 5 5-5 5"/></svg><span>'+esc(logout.title)+'</span>';
 if(workspace){
  const links=workspace.menu(member.roles);
  const groups={home:workspace.t('基础设施','Infrastructure'),users:workspace.t('身份与权限','Identity'),health:workspace.t('系统运维','Operations')};
  pageNavigation(links,groups,workspace.navTitle,member.subject||member.name);
  $('#account').textContent=member.name;
  $('#role').textContent=member.roles.map(r=>roles[r]).filter(Boolean).join(' · ')||workspace.t('普通用户','Member');
  $('#crumb').textContent=$('#title').textContent=workspace.navTitle(page);
  $('#subtitle').textContent=pages[page][1]();
  return;
 }
 const links=Object.keys(pages).filter(k=>admin||k==='permissions'&&model.roles.includes('Auditor')||!['cloud','permissions','dns','users','mailboxes','mailsecurity','endpoints','databases','recovery'].includes(k));
 pageNavigation(links,{cert:ui('证书服务','Certificate services'),[admin?'dns':'server']:ui('基础设施','Infrastructure')},k=>pages[k][0],model.subject);
 $('#account').textContent=model.name||$('#signin').dataset.user||model.subject;
 $('#role').textContent=model.roles.map(r=>roles[r]).filter(Boolean).join(' · ');
 $('#crumb').textContent=$('#title').textContent=pages[page][0];$('#subtitle').textContent=pages[page][1]();
}
async function load(){
 const id=++epoch;clearTimeout(poll);
 if(workspace){
  const me=await api('workspace');if(id!==epoch)return;
  member=me;
  if(!workspace.menu(me.roles).includes(page))page='desk';
  if(page==='desk'||page==='profile'){
   admin=operator=false;model=null;services=[];certs=[];jobs=[];records=[];users=[];mailboxes=null;activity=null;
   sessionStorage.setItem('trustforge.page',page);
   $('#app').hidden=false;$('#login').hidden=true;nav();
   $('#actions').replaceChildren();$('#content').innerHTML=workspace.content(me);
   return;
  }
 }
 const m=await api(workspace&&!member.roles.some(r=>['PlatformAdmin','CertificateOperator','Auditor'].includes(r))?'application-console':'console');if(id!==epoch)return;
 model=m;({services,certificates:certs,jobs}=m.inventory);admin=m.roles.includes('PlatformAdmin');operator=admin||m.roles.includes('CertificateOperator');
 if(!workspace&&!admin&&['users','mailboxes','mailsecurity','dns','cloud','endpoints','databases','recovery'].includes(page))page='home';
 try{sessionStorage.setItem('trustforge.page',page)}catch{}
 $('#app').hidden=false;$('#login').hidden=true;nav();
 $('#actions').innerHTML='';$('#content').innerHTML=ui('<div class="empty">正在加载…</div>','<div class="empty">Loading…</div>');
 try{
  if(page==='alerts'||page==='audit'){
   const result=await api(page==='alerts'?'certificate-alerts?limit=100':'audit/export?limit=100');
   if(id!==epoch)return;activity=result;
  }
  if(page==='mailsecurity'||(admin&&page==='alerts')){
   const result=await api('admin/mail-security');if(id!==epoch)return;mailSecurity=result;
  }
  if(page==='databases'){
   const result=await api('admin/databases');if(id!==epoch)return;dbReport=result;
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
   catch(e){if(id!==epoch)return;toast(ui('资源扫描失败：','Resource scan failed: ')+e.message)}
  }
  if(page==='dns'){
   const stats=await api('admin/dns/overview');if(id!==epoch)return;dnsStats=stats;
   if(!m.zones.includes(zone))zone=m.zones[0];
   const list=zone?await api('admin/dns?zone='+encodeURIComponent(zone)):[];if(id!==epoch)return;records=list;
  }
  if(page==='mailboxes'){
   const list=await api('admin/mailboxes?offset='+offset+'&search='+encodeURIComponent(query));
   if(admin&&list.enabled)list.delegations=await api('admin/mail-delegations');
   if(id!==epoch)return;mailboxes=list;
  }
  if(page==='permissions'){
   const data=await api(admin?'admin/permissions':'permission-audit');if(id!==epoch)return;permissions=data;
  }
  if(page==='cloud'||page==='users'||page==='permissions'&&admin){
   const list=await api((page==='cloud'?'admin/cloud':'admin/users')+'?offset='+offset+'&search='+encodeURIComponent(query));if(id!==epoch)return;users=list;
  }
  render();
  if((page==='ca'&&admin&&lifecycle?.pinPending)||(['home','jobs','cert'].includes(page)&&jobs.some(j=>!j.finishedAt))||
     (['server','jobs'].includes(page)&&m.checks?.some(r=>!r.checkedAt)))
   poll=setTimeout(()=>{if(!$('dialog').open)load().catch(e=>toast(e.message))},4500);
 }catch(e){if(id===epoch)$('#content').textContent=e.message;throw e}
}
function certStatus(c){
 if(!c)return [ui('未签发','Not issued'),''];
 if(c.revocation)return c.revocation==='Revoked'?[ui('已吊销','Revoked'),'bad']:[ui('吊销处理中','Revocation pending'),'warn'];
 const t=Date.parse(c.certificateNotAfter)-Date.now();
 if(!Number.isFinite(t))return [ui('未知','Unknown'),''];
 return t<=0?[ui('已过期','Expired'),'bad']:t<=30*86400000?[ui('30 天内到期','Expires within 30 days'),'warn']:[ui('有效','Valid'),'good'];
}
const applications={get 'trustforge-web'(){return ui('TrustForge · 审计员','TrustForge · Auditor')},nextcloud:'Nextcloud',stalwart:'Mailnora',technitium:'Technitium DNS'};
const teamName=t=>t.name==='stalwart'?applications.stalwart:t.name;
const delivery={
 get Delivered(){return ui('已投递','Delivered')},
 get Pending(){return ui('待投递','Pending')},
 get Failed(){return ui('投递失败','Delivery failed')}
};
const abnormal=r=>!!r&&(r.error||r.issues.length||r.live.some(x=>x.issues.length));
function healthPanel(actions,search){
 const results=currentServices().map(s=>health.get(s.id)).filter(Boolean);
 const total=currentServices().length,errors=results.filter(abnormal).length,active=results.filter(r=>r.running).length;
 actions.innerHTML=scanning?tag(ui('正在检查 ','Checking ')+results.length+' / '+total,'warn'):btn('inspect',ui('检查全部服务器','Check all servers'),'','primary');
 const summary=[['server',ui('已检查','Checked'),results.length+' / '+total],['health',ui('需要处理','Needs attention'),errors],['jobs',ui('任务进行中','Jobs running'),active],
  ['renew',ui('已启用 30 天续期','30-day renewal enabled'),results.filter(r=>r.enabled&&r.renewalEnabled&&r.leadDays===30).length]];
 const metrics='<div class="metrics">'+summary.map(([k,label,n])=>'<div class="metric">'+icon(k)+label+'<b>'+n+'</b></div>').join('')+'</div>';
 const rows=currentServices().map(s=>{
  const r=health.get(s.id);
  const check=scanning?'':btn('inspect',ui('检查','Check'),s.id);
  if(!r||r.error)return row(nameOf(s),r?tag(r.error,'bad'):tag(scanning?ui('检查中','Checking'):ui('待检查','Not checked')),'—','—','—',check);
  const renew=tag(r.enabled&&r.renewalEnabled?ui('提前 ','Lead time: ')+Number(r.leadDays.toFixed(3))+ui(' 天',' days'):ui('未启用','Disabled'),r.enabled&&r.renewalEnabled&&r.leadDays===30?'good':'warn')+
   ui('<small>进入窗口<br>','<small>Window opens<br>')+date(r.due)+'</small>';
  const retry=r.retry?tag(states[r.retry.state]||r.retry.state,r.retry.state==='Succeeded'?'good':'warn'):
   r.next?tag(ui('最早可重试','Earliest retry'),'warn')+'<small>'+date(r.next)+'</small>':r.lastFailure?ui('无关联重试','No related retry'):ui('暂无失败记录','No failures recorded');
  const alert=r.failureAlert||r.lastAlert;
  const state=abnormal(r)?tag(ui('需处理','Action required'),'bad'):r.running?tag(ui('执行中','Running'),'warn'):tag(ui('正常','Healthy'),'good');
  const live=r.live.map(x=>'<small>'+esc(x.domain)+' · '+x.port+'</small>'+
   (x.days!=null?'<strong>'+x.days+ui(' 天</strong> · ',' days</strong> · ')+(Date.parse(x.expires)<=Date.now()?ui('已过期','Expired'):ui('剩余 ','Remaining: ')+Math.floor((Date.parse(x.expires)-Date.now())/86400000)+ui(' 天',' days'))+'<small>'+date(x.expires)+'</small>':'')+
   (x.issues.length?tag(x.issues.join('、'),'bad'):tag(ui('验证通过','Verified'),'good'))).join('<hr>')||ui('未取得在线证书','Live certificate unavailable');
  return row(nameOf(s)+state+'<small>'+esc(r.issues.join(' · '))+'</small><small>'+date(r.checkedAt)+'</small>',live,renew,
   retry+ui('<small>最近任务 · ','<small>Latest job · ')+esc(states[r.latest?.state]||ui('暂无','None'))+'</small>',
   alert?tag(delivery[alert.deliveryState]||alert.deliveryState,alert.deliveryState==='Delivered'?'good':'warn')+'<small>'+date(alert.occurredAt)+'</small>':ui('暂无告警','No alerts'),
   btn('report',ui('详情','Details'),s.id)+check+(operator&&!scanning&&(r.repair.issue||r.repair.policy)?btn('repair',ui('一键修复','Repair'),s.id,'primary'):''));
 });
 return metrics+table(ui('服务检查结果','Service checks'),ui('服务 / 检查时间|在线证书 / 到期时间|自动续期|失败重试|告警|操作','Service / checked|Live certificate / expiry|Renewal|Retries|Alerts|Actions'),rows,search)+
  ui('<p>按登记地址与域名验证证书。检查不会修改服务器。重试和告警显示最近一次自动续期失败的记录，详情中可查看错误阶段及指纹。</p>','<p>Checks use the registered address and domain without changing the server. Retry and alert details refer to the latest renewal failure. Open Details for the failure stage and fingerprint.</p>');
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
 const job=j=>j?esc(states[j.state]||j.state)+' · '+date(j.createdAt)+'<small>'+esc(j.failureStage)+' '+esc(j.id)+'</small>':ui('无','None');
 const alert=a=>a?esc(a.kind)+' · '+esc(delivery[a.deliveryState]||a.deliveryState)+' · '+a.attemptCount+ui(' 次 · ',' attempts · ')+date(a.occurredAt):ui('无','None');
 return ui('<p>后台证书到期 ','<p>Managed certificate expires ')+date(r.expires)+'</p><code class="wrap">'+esc(r.fingerprint||ui('无活动证书','No active certificate'))+'</code>'+
  r.live.map(x=>'<p>'+esc(x.domain)+' · '+x.port+' · '+esc(x.issues.join('，')||ui('验证通过','Verified'))+'</p><code class="wrap">'+esc(x.fingerprint||ui('未取得指纹','Fingerprint unavailable'))+'</code>').join('')+
  ui('<p>每 ','<p>Scan every ')+r.scanMinutes+ui(' 分钟扫描，自动任务结束后至少间隔 ',' minutes. Minimum interval after automatic jobs: ')+r.retryMinutes+ui(' 分钟。</p>',' minutes.</p>')+
  ui('<p>最近任务　','<p>Latest job  ')+job(r.latest)+ui('</p><p>最近自动续期失败　','</p><p>Latest renewal failure  ')+job(r.lastFailure)+ui('</p><p>关联重试　','</p><p>Related retry  ')+job(r.retry)+'</p>'+
  ui('<p>失败告警　','<p>Failure alert  ')+alert(r.failureAlert)+ui('</p><p>最新告警　','</p><p>Latest alert  ')+alert(r.lastAlert)+'</p>'+
  ui('<p>端口不通请检查开机状态、防火墙和监听配置。投递失败请检查内网告警接收端。无失败记录时无法从历史确认重试是否执行。</p>','<p>If a port is unreachable, check power, firewall and listeners. For delivery failures check the alert receiver. Retry history is unavailable without a recorded failure.</p>');
}
function setupWizard(){
 if(!admin)return '';
 const s=lifecycle?.state;
 if(!s)return '<div class="notice">'+ui('首次部署向导尚未启动，请检查 trustforge-ca.timer。','Check trustforge-ca.timer to start the setup wizard.')+'</div>';
 const p=s.onboarding, pending=lifecycle.pinPending, stale=Date.now()/1000-s.updated>180;
 const ready=p&&s.setupStatus==='ready'&&!stale;
 const issues={
  template:ui('缺少 EndpointSetup.exe 模板，请修复安装包。','Restore the EndpointSetup.exe template.'),
  config:ui('请检查门户 config.json。','Check the portal config.json.'),
  generation:ui('请核对门户 DNS、本机 IP 和根证书，详见下方告警。','Check portal DNS, local IP, root certificate and alerts below.'),
  mismatch:ui('下载大小或摘要不匹配，请检查 Nginx。','Size or hash mismatch. Check Nginx.'),
  unreachable:ui('无法连接本机 HTTP 入口，请检查 Nginx。','Cannot reach local HTTP. Check Nginx.')
 };
 const reason=issues[s.setupStatus]||(/^http\d+$/.test(s.setupStatus)?'HTTP '+s.setupStatus.slice(4)+' · Nginx':ui('每分钟自动生成并检测，请稍后刷新。','Generated and checked every minute. Refresh shortly.'));
 const protectedPin=s.pinError==='protected'||s.phase!=='idle'||s.counter!==0;
 let action=ui('仅超级管理员可首次绑定。','Only a super administrator can perform initial binding.');
 if(s.pin)action='<code>'+esc(s.pin)+'</code>';
 else if(protectedPin)action=ui('检测到历史绑定或轮换，请人工核对。','Check previous binding or rotation.');
 else if(pending)action=ui('等待服务器验证，约一分钟。','Waiting for verification (about one minute).');
 else if(model.roles.includes('SuperAdmin')&&s.setupStatus==='unbound')
  action=(s.pinError==='invalid'?ui('验证失败，请核对授权码与公钥。','Verification failed. Check the code and key.'):'')+
   btn('firstPin',ui('初始化签名公钥','Bind signing key'),'','primary')+' '+btn('caDownload',ui('下载离线工具','Offline tool'),'rotate.py');
 return table(ui('首次部署向导','First deployment'),ui('步骤|状态|操作与说明','Step|Status|Instructions'),[
  row(ui('1　离线签名公钥','1　Offline signing key'),s.pin?tag(ui('已绑定','Bound'),'good'):tag(pending?ui('验证中','Checking'):ui('待绑定','Not bound'),'warn'),action),
  row(ui('2　生成 Windows 安装包','2　Build Windows Setup'),p?tag(ui('已生成','Built'),'good'):tag(ui('尚未就绪','Not ready'),'warn'),
    p?'SHA-256 <code>'+esc(p.sha256)+'</code>':!s.pin?ui('绑定后自动生成，无需重新安装服务器。','Generated automatically after binding.'):esc(reason)),
  row(ui('3　下载检测','3　Download check'),ready?tag('HTTP 200 · SHA-256','good'):tag(ui('未通过','Not verified'),'warn'),
    stale?ui('状态已过期，请检查 trustforge-ca.timer。','Status stale. Check trustforge-ca.timer.'):ready?
     '<code>http://'+esc(p.address)+'/TrustForge-Setup.exe</code><br>'+btn('setupDownload',ui('下载已校验安装包','Download verified installer'))+' · '+esc(date(s.updated*1000)):
     ui('请勿分发未验证的文件。','Do not distribute unverified files.'))
 ],btn('go',ui('刷新状态','Refresh status'),'ca'));
}
async function pinSigningKey(d){
 const invalid=ui('请选择原始 signing.pem 公钥并核对离线机 SHA-256。','Select the original signing.pem and check its offline SHA-256.');
 if(!d.pem||d.pem.size>2048||!d.pem.size)throw Error(invalid);
 const raw=await d.pem.arrayBuffer(), pem=new TextDecoder().decode(raw);
 const hex=buf=>Array.from(new Uint8Array(buf),b=>b.toString(16).padStart(2,'0')).join('');
 const fingerprint=hex(await crypto.subtle.digest('SHA-256',raw));
 if(!/^-----BEGIN PUBLIC KEY-----\n[A-Za-z0-9+\/=\n]+-----END PUBLIC KEY-----\n$/.test(pem)||fingerprint!==d.fingerprint.trim().toLowerCase())throw Error(invalid);
 const root=lifecycle.state.current,enc=new TextEncoder();
 const key=await crypto.subtle.importKey('raw',enc.encode(d.code.trim().toLowerCase()),{name:'HMAC',hash:'SHA-256'},false,['sign']);
 const proof=hex(await crypto.subtle.sign('HMAC',key,enc.encode('first-pin:'+root+':'+fingerprint)));
 await api('admin/ca-first-pin','POST',{pem,fingerprint,root,proof});
 return ui('已提交公钥，等待服务器验证。','Submitted for server verification.');
}
function rotationPanel(){
 if(!admin||!lifecycle?.available)return '';
 const {state:s,devices,history,proposal}=lifecycle;
 const phases={idle:ui('监测中','Monitoring'),sign:ui('等待离线签名','Awaiting offline signature'),publish:ui('等待分发审批','Awaiting distribution approval'),activate:ui('并行信任 · 等待切换审批','Dual trust · awaiting switch approval')};
 const ready=devices.filter(d=>d.ready).length,now=Date.now()/1000;
 const notices=[...s.alerts];
 if(now-s.updated>600)notices.push(ui('巡检超过 10 分钟未更新，请检查 trustforge-ca.timer','Check trustforge-ca.timer. Last scan was over 10 minutes ago.'));
 for(const d of devices){
  if(d.status==='failed')notices.push(d.name+ui(' 安装失败',' installation failed'));
  if(d.seen&&now-d.seen>86400)notices.push(d.name+ui(' 超过 24 小时未回报',' has not reported in 24 hours'));
 }
 const alerts=notices.length?table(ui('CA 与终端告警','CA and endpoint alerts'),ui('异常项','Issue'),notices.map(n=>row(tag(n,'warn')))):'';
 if(page==='alerts')return alerts;
 const controls=s.phase==='idle'?btn('rotation',ui('生成签名请求','Generate signing request'),'request'):
  s.phase==='sign'?'':btn('rotation',s.phase==='publish'?ui('审批分发','Approve distribution'):ui('审批切换','Approve switch'),proposal,'primary');
 const details=[row(ui('当前阶段','Current phase'),esc(phases[s.phase]),controls),
  row(ui('到期倒计时','Time to expiry'),ui('根证书 ','Root: ')+s.rootDays+ui(' 天 · 中间证书 ',' days · Intermediate: ')+s.issuerDays+ui(' 天',' days'),ui('最近巡检 ','Last check ')+date(s.updated*1000)),
  row(ui('独立签名公钥 · SHA-256','Independent signing key · SHA-256'),esc(s.pin||ui('未固定，请先在本机执行 trustforge-ca pin','Not pinned. Run trustforge-ca pin locally first.')),ui('请通过独立渠道核对','Verify via an independent channel'))];
 if(s.phase==='sign')details.push(row(ui('离线请求 SHA-256','Offline request SHA-256'),esc(s.requestHash),btn('caDownload',ui('下载签名请求','Download signing request'),'request.json')+ui('签名后执行 trustforge-ca stage','Run trustforge-ca stage after signing')));
 details.push(row(ui('终端安装文件','Endpoint installers'),btn('caDownload','Windows x64','trustforge-agent.exe')+btn('caDownload',ui('PowerShell 安装脚本','PowerShell installer'),'install-windows.ps1'),
  btn('caDownload','Linux x64','trustforge-agent')+btn('caDownload',ui('Linux 安装脚本','Linux installer'),'install-linux.sh')));
 if(s.pin)details.push(row(ui('离线介质','Offline media'),btn('caDownload',ui('签名公钥','Signing public key'),'signing.pem'),s.distributed?btn('caDownload',ui('已批准更新包 · 第 ','Approved package · generation ')+s.distributed+ui(' 代',' '),'update.json'):ui('尚未分发','Not distributed')));
 if(['publish','activate'].includes(s.phase))details.push(row(ui('候选根 SHA-256','Candidate root SHA-256'),esc(s.candidate),ui('第 ','Generation ')+s.counter+ui(' 代',' ')),row(ui('签名包 SHA-256','Signed package SHA-256'),esc(s.digest),ui('两名不同管理员须在 24 小时内分别确认','Two different administrators must confirm within 24 hours')));
 return alerts+table(ui('CA 生命周期','CA lifecycle'),ui('项目|状态|操作与说明','Item|Status|Actions and guidance'),details)+
  table(ui('信任设备 · ','Trusted devices · ')+(s.phase==='activate'?ready+'/'+devices.length+ui(' 已确认',' confirmed'):devices.length+ui(' 台登记',' registered')),ui('设备|安装结果|证书指纹|最近回报','Device|Installation|Certificate fingerprint|Last report'),
   devices.map(d=>row(esc(d.name)+btn('retireCA',ui('注销','Decommission'),d.id),tag(d.ready?ui('已确认','Confirmed'):({new:ui('未上线','Offline'),installed:ui('已安装','Installed'),failed:ui('安装失败','Installation failed'),check:ui('已连接','Connected')})[d.status],d.ready?'good':d.status==='failed'?'bad':''),esc(d.fingerprint||'—'),d.seen?date(d.seen*1000):'—')),
   s.pin?btn('rotation',ui('登记设备','Register device'),'enroll','primary'):'')+
  table(ui('近期审批','Recent approvals'),ui('管理员|阶段与任务编号|时间','Administrator|Phase and job ID|Time'),history.map(v=>row(esc(v.user),esc(v.proposal)+' '+tag(v.complete?ui('已复核','Reviewed'):ui('发起','Initiated')),date(v.at*1000))));
}
function caPanel(actions){
 if(!ca?.configured)return ui('<div class="notice">本机尚未配置 CA 门户，请按操作文档完成一体化升级。</div>','<div class="notice">CA portal unavailable. Complete the appliance upgrade described in the operations manual.</div>');
 const link=(url,label)=>'<a target="_blank" rel="noopener noreferrer" href="'+esc(url)+'">'+esc(label)+'</a>';
 const status=ok=>ok?tag(ui('正常','Healthy'),'good'):tag(ui('检查失败','Check failed'),'bad');
 const site=services.find(s=>s.host==='127.0.0.1'&&s.healthCheckId==='nginx-health-ca'&&s.chainPath==='/etc/nginx/trustforge/ca/current/chain.pem');
 actions.innerHTML=btn('go',ui('证书健康检查','Certificate health'),'health')+link(ca.origin,ui('打开证书门户 ↗','Open certificate portal ↗'));
 const item=(name,c,file)=>{
  const left=Math.ceil((Date.parse(c.until)-Date.now())/86400000);
  return row('<strong>'+name+'</strong><small>'+esc(c.subject)+'</small>'+link(ca.origin+file,ui('下载 PEM','Download PEM'))+
   (file==='root.crt'?' · '+link(ca.origin+'root.cer',ui('下载 DER','Download DER')):''),
   date(c.from)+ui('<small>至 ','<small>to ')+date(c.until)+'</small>'+
   (Date.parse(c.from)>Date.now()?tag(ui('尚未生效','Not yet valid'),'bad'):left<=0?tag(ui('已过期','Expired'),'bad'):tag(ui('剩余 ','Remaining: ')+left+ui(' 天',' days'),left<=90?'warn':'good')),
   '<code>'+esc(c.fingerprint.match(/../g).join(':'))+'</code>');
 };
 return table(ui('服务检查','Service checks'),ui('检查项|当前状态|访问地址','Check|Current status|URL'),[
  row(ui('证书门户 · 根证书比对','Certificate portal · root comparison'),status(ca.portal),link(ca.origin,ca.origin)),
  row('step-ca',status(ca.healthy),esc(new URL('/health',ca.directory).href)),
  row('ACME · DNS-01',status(ca.acme),esc(ca.directory)),
  row(ui('吊销列表 · 下载','Revocation list · download'),ca.crlEnabled?status(ca.crlAvailable):tag(ui('未启用','Disabled')),link(ca.crl,ca.crl))
 ])+table(ui('信任链','Trust chain'),ui('证书|有效期|SHA-256 指纹','Certificate|Validity|SHA-256 fingerprint'),[
  item(ui('根证书','Root certificate'),ca.root,'root.crt'),item(ui('中间证书','Intermediate certificate'),ca.intermediate,'intermediate.crt')
 ])+table(ui('签发与恢复','Issuance and recovery'),ui('项目|说明','Item|Description'),[
  row(ui('ACME 默认有效期（部署时）','Default ACME lifetime at deployment'),ca.duration==='2160h'?ui('90 天','90 days'):esc(ca.duration||ui('继承 CA 配置','Use CA settings'))),
  row(ui('门户自动续期','Portal auto-renewal'),site?.enabled&&site.renewalEnabled?ui('提前 ','Lead time: ')+minutes(site)/1440+ui(' 天',' days'):tag(ui('未托管或未开启','Unmanaged or disabled'),'warn')),
  row(ui('备份与恢复','Backup and recovery'),ui('维护窗口内停止签发，离线加密备份 /etc/step-ca、平台配置和数据库。恢复后核对原根指纹，按操作文档重新生成门户并检查续期。','Pause issuance during maintenance. Encrypt and back up /etc/step-ca, platform settings and the database offline. After recovery verify the original root fingerprint, rebuild the portal and check renewal.'))
 ]);
}
const drLabels={
 get backup(){return ui('本机加密备份','Encrypted local backup')},
 get nas(){return ui('NAS 加密备份','Encrypted NAS backup')},
 get verify(){return ui('本机全量校验','Verify local backup')},
 get 'check-nas'(){return ui('NAS 全量校验','Verify NAS backup')},
 get sync(){return ui('启用主区传送和通知','Enable zone transfers and notifications')},
 get probe(){return ui('核对主从序列号','Compare DNS serials')},
 get disable(){return ui('关闭定时备份','Disable scheduled backups')},
 get daily(){return ui('设置每日 NAS 备份','Schedule daily NAS backup')}
};
function databasePanel(d){
 if(!d?.databases)return ui('<p>暂无采集结果，请检查 trustforge-db-status.timer。</p>','<p>No report. Check trustforge-db-status.timer.</p>');
 const size=n=>(n/1048576).toLocaleString(undefined,{maximumFractionDigits:1})+' MiB';
 const when=n=>esc(new Date(n*1000).toLocaleString());
 const stale=Date.now()/1000-d.updated>300;
 const late=!d.history?.length||Date.now()/1000-d.history[0].verified>93600;
 return '<p>'+ui('采集时间 ','Sampled ')+when(d.updated)+' · '+ui('备份盘剩余 ','Backup space available ')+size(d.free)+'</p>'+
 (stale?ui('<div class="notice">采集已过期</div>','<div class="notice">Sample expired</div>'):'')+
 table('PostgreSQL 17',ui('数据库|状态|版本|占用空间|连接数','Database|Status|Version|Size|Connections'),d.databases.map(x=>row(esc(x.name),stale?'—':x.online?ui('可连接','Online'):ui('异常','Unavailable'),x.online?Math.floor(x.version/10000)+'.'+x.version%10000:'—',x.online?size(x.size):'—',x.online?String(x.connections):'—')))+
 (d.failed||late?ui('<div class="notice">备份验证失败或超过 26 小时未更新</div>','<div class="notice">Backup failed or overdue</div>'):'')+
 table(ui('已通过恢复验证的备份','Restore-tested backups'),ui('备份编号（UTC）|验证时间|压缩大小','Backup (UTC)|Verified|Compressed size'),(d.history||[]).map(x=>row(esc(x.id),when(x.verified),size(x.size))))+
 ui('<p>每天 02:15（服务器时间）备份并在临时库恢复验证，保留最近 7 组。正式恢复须在服务器确认。邮件通知在告警中心设置。</p>','<p>Daily at 02:15 server time. Seven verified sets retained. Production recovery requires server confirmation. Configure email under Alerts.</p>');
}
function recoveryPanel(actions){
 if(!recovery.available)return ui('<div class="notice">未安装恢复工具，请按操作手册完成一体机升级。</div>','<div class="notice">Recovery tools missing. Follow the appliance upgrade guide.</div>');
 const s=recovery.state||{},p=s.peer,e=s.dns||{},c=s.current;
 const op=k=>btn('dr',drLabels[k],k);
 const badge=v=>v?tag(esc(v.result==='成功'?ui('成功','Succeeded'):v.result==='失败'?ui('失败','Failed'):v.result),v.result==='成功'?'good':v.finished?'bad':'warn')+(v.snapshot?ui('<small>快照 ','<small>Snapshot ')+esc(v.snapshot)+'</small>':''):ui('尚无记录','No records');
 actions.innerHTML=btn('dr',ui('立即加密备份','Back up now'),'backup','primary')+op('nas');
 return ui('<div class="notice">备份会短暂停止 DNS、平台、Keycloak 和 CA。请先确认备用解析可用并进入维护窗口。请离线保管 /etc/trustforge-dr，恢复仅限服务器命令行。</div>','<div class="notice">Backups briefly stop DNS, TrustForge, Keycloak and the CA. Check secondary DNS and start a maintenance window first. Store /etc/trustforge-dr offline. Restore from the server command line only.</div>')+
 table(ui('任务状态','Job status'),ui('操作|时间|进度','Actions|Time|Progress'),[
  row(esc(drLabels[c?.action]||c?.action||ui('暂无操作','No activity')),date(c?.started),badge(c)),
  ...(recovery.pending?[row(esc(recovery.pending),'—',ui('等待执行','Pending'))]:[])])+
 table(ui('加密仓库','Encrypted repository'),ui('目标|上次成功备份|最近备份操作|上次全量校验|操作','Target|Last successful backup|Latest backup activity|Last full verification|Actions'),['backup','nas'].map((k,i)=>{
   const v=i?'check-nas':'verify';
   return row(i?'NAS · /mnt/trustforge-backup':ui('本机','Local'),date(s.lastSuccess?.[k]),badge(s[k])+'<small>'+date(s[k]?.finished)+'</small>',badge(s[v])+'<small>'+date(s[v]?.finished)+'</small>',op(v));
 }))+
 table(ui('定时备份','Scheduled backup'),ui('周期|准备条件|操作','Schedule|Prerequisites|Actions'),[row(s.hour==null?ui('已关闭','Off'):ui('每日 ','Daily at ')+s.hour+ui(':00（服务器本地时间）',':00 (server time)'),ui('先挂载 NAS 并运行 sudo trustforge-dr init --nas','Mount the NAS and run sudo trustforge-dr init --nas'),op('daily')+(s.hour==null?'':op('disable')))])+
 table(ui('DNS 主从同步','DNS replication'),ui('主区|辅助机|主 / 从 SOA|最近检查|操作','Primary zone|Secondary server|Primary / secondary SOA|Last check|Actions'),p?[row(esc(p.zone),esc(p.address),esc((e.primary??'—')+' / '+(e.secondary??'—')),badge(e)+'<small>'+date(e.finished)+'</small>',op('sync')+op('probe'))]:[],ui('请先配置两端 TSIG 和辅助区，在主机用 trustforge-dr peer 绑定辅助机。','Configure TSIG on both servers and set up the secondary zone. Run trustforge-dr peer on the primary to link the secondary.'));
}
function endpointPanel(actions,search){
 if(!lifecycle?.available)return ui('<div class="notice">请先启用 CA 生命周期管理。</div>','<div class="notice">Enable CA lifecycle management first.</div>');
 const ds=lifecycle.devices, vpn={openvpn:'OpenVPN',sangfor:ui('深信服 SSL VPN','Sangfor SSL VPN'),huawei:ui('华为防火墙 VPN','Huawei firewall VPN'),multiple:ui('多个隧道同时连接','Multiple active tunnels')}, modes={native:ui('VPN 原生','Native VPN'),primary:ui('主 DNS','Primary DNS'),secondary:ui('备用 DNS','Secondary DNS'),offline:ui('未匹配 VPN','No matching VPN'),disabled:ui('未配置分流','Split DNS not configured'),conflict:ui('配置冲突','Configuration conflict'),unreachable:ui('主备均不可达','Both servers unreachable')};
 const recent=d=>d.heartbeat*1000>Date.now()-600000;
 const check=(name,ok)=>tag(name+(ok?' ✓':' ×'),ok?'good':'bad');
 actions.innerHTML=btn('go',ui('刷新','Refresh'),'endpoints')+btn('networkPolicy',ui('手动策略','Manual policy'))+btn('publishPolicy',ui('统一下发策略','Publish policy'),'','primary')+btn('rotation',ui('登记设备','Register device'),'enroll','primary');
 const p=lifecycle.policy;
 return table(ui('办公终端策略','Endpoint policy'),ui('版本|域名 / 模式|DNS|操作','Version|Domain / mode|DNS|Actions'),[row('v'+(lifecycle.revision||0),p?esc(p.domain)+' · '+esc(policyModes[policyMode(p)]):ui('未启用','Disabled'),p?esc([p.primary,p.secondary].filter(Boolean).join(' / ')):'—',p?btn('withdrawPolicy',ui('撤回','Withdraw')):'—')])+
 ((lifecycle.waiting||[]).length?table(ui('待确认的办公电脑','Computers awaiting approval'),ui('申请人|计算机名|设备编号|操作','Applicant|Computer name|Device ID|Actions'),lifecycle.waiting.map(d=>row(esc(d.user),esc(d.name),esc(d.id.slice(0,12)),btn('accept',ui('批准','Approve'),d.id)+btn('reject',ui('拒绝','Reject'),d.id)))):'')+
 table(ui('终端 · ','Endpoints · ')+ds.filter(recent).length+' / '+ds.length+ui(' 最近 10 分钟在线',' online in the last 10 minutes'),ui('设备 / 系统|VPN 分流|DNS 探测|最近网络回报|最近诊断|操作','Device / OS|VPN split DNS|DNS probes|Latest network report|Latest diagnostics|Actions'),ds.map(d=>{
  const n=d.network,t=d.diagnostic;
  return row('<strong>'+esc(d.name)+'</strong><small>'+esc(d.user||'—')+'</small><small>'+esc(n?.os||ui('未回报','No report'))+(n?.revision?' · v'+esc(n.revision):'')+'</small>',
   n?esc(vpn[n.vpn?.replace('-native','')]||'')+'<small>'+esc([n.adapter,n.prefix].filter(Boolean).join(' · '))+'</small>'+tag(modes[n.mode],['native','primary'].includes(n.mode)?'good':'warn'):'—',
   n?.mode==='native'?check(ui('系统解析','System DNS'),n.system):['primary','secondary','unreachable'].includes(n?.mode)?check(ui('主','Primary'),n.primary)+(n.hasBackup?check(ui('备','Secondary'),n.secondary):''):'—',
   n?date(d.heartbeat*1000)+(recent(d)?'':tag(ui('已过期','Expired'),'warn')):ui('等待新版客户端','Waiting for client upgrade'),
   d.pending?ui('等待终端响应','Awaiting device response'):t?check(ui('系统解析','System DNS'),t.system)+check('HTTPS',t.https)+'<small>'+date(d.tested*1000)+'</small>':'—',
   (d.pending?'':btn('diagnoseEndpoint',ui('一键诊断','Run diagnostics'),d.id))+btn('retireCA',ui('注销','Decommission'),d.id));
 }),search,ui('员工在工作台首页下载 Windows 安装程序，安装后在此批准。','Employees download Windows Setup from the workspace. Approve devices here after installation.'))+
 table(ui('客户端与接入','Clients and enrollment'),ui('平台|下载|说明','Platform|Download|Description'),[
 row('Windows x64',btn('caDownload',ui('下载 MSI','Download MSI'),'TrustForgeEndpoint.msi'),ui('安装后以管理员身份完成登记或迁移。','Complete enrollment or migration as an administrator after installation.')),
 row('Linux x64',btn('caDownload',ui('客户端','Client'),'trustforge-agent')+btn('caDownload',ui('安装脚本','Install script'),'install-linux.sh'),ui('使用 systemd-resolved，需独立 VPN 网卡。','Requires systemd-resolved and a dedicated VPN interface.')),
 row(ui('离线签名公钥','Offline signing key (public)'),lifecycle.state.pin?btn('caDownload',ui('下载公钥','Download public key'),'signing.pem'):ui('请先固定公钥','Pin the public key first'),esc(lifecycle.state.pin||'—'))])+
 ui('<p>员工在工作台首页下载个人安装包。Windows Server 和 Linux 可使用手动策略。诊断请求有效期 15 分钟，终端能访问工作台时才会回报。断网时请在本机执行 diagnose。</p>','<p>Employees can download personal installers from the workspace. Windows Server and Linux support manual policies. Diagnostic requests expire in 15 minutes and require workspace connectivity. Run diagnose locally when offline.</p>');
}
let mailSecurity;
function mailReport(alertsOnly=false){
 const report=mailSecurity?.report;
 if(!report)return alertsOnly?'':'<div class="notice">'+ui('等待首次巡检。请确认已在主机接入 Mailnora。','Waiting for the first check. Confirm the Mailnora integration is configured.')+'</div>';
 const issues=report.checks.filter(c=>['warning','error'].includes(c.status));
 const rows=alertsOnly?issues:report.checks;
 if(alertsOnly&&!issues.length)return '';
 const labels={ok:ui('正常','OK'),manual:ui('手动管理','Manual'),warning:ui('需核对','Review'),error:ui('异常','Error')};
 const messages={manual:ui('未启用受限更新','Scoped updates disabled'),address:ui('授权地址与邮件主机不符','Source IP differs from mail host'),conflict:ui('已有策略或密钥冲突，未覆盖','Existing policy or key conflict'),dns:ui('检查区域和 DNS 接口','Check zone and DNS API'),missing:ui('缺少公钥','Missing public key'),invalid:ui('公钥无效、截断或重复','Invalid, truncated or duplicate key'),tls:ui('证书或 TLS 校验失败','Certificate or TLS failure'),offline:ui('服务不可达或响应异常','Unavailable or invalid response'),banner:ui('邮件协议响应异常','Unexpected greeting'),config:ui('接入配置异常','Invalid configuration'),client:ui('统一登录客户端需核对','Review SSO client')};
 const title=ui('邮件安全','Mail security')+' · '+report.domain+' · '+date(report.at);
 const tools=alertsOnly?btn('go',ui('查看详情','Details'),'mailsecurity'):tag(ui('需处理 ','Issues ')+issues.length,issues.length?'bad':'good');
 return table(title,ui('检查项目|状态|结果|证书到期时间','Check|Status|Details|Certificate expires'),rows.map(c=>row(esc(c.name),tag(labels[c.status],({ok:'good',warning:'warn',error:'bad'})[c.status]||''),esc(Object.hasOwn(messages,c.detail)?messages[c.detail]:c.detail||'—'),date(c.expires))),tools)+
 (alertsOnly?'':'<div class="notice">'+ui('每 5 分钟检查本机权威区域和邮件服务，证书到期前 14 天预警。策略检查不代表实际邮件认证通过。','Checks local authoritative DNS and mail services every five minutes. Certificates warn at 14 days. Policy checks do not verify individual messages.')+'</div>'+
 '<section class="panel"><div class="bar"><h2>'+ui('DKIM 公钥同步与轮换','DKIM publication and rotation')+'</h2></div><div class="empty">'+ui('由 Mailnora 生成和保管私钥。配对后只允许邮件主机更新选择器 TXT。TSIG 正常仅表示本端已授权，仍需在 Mailnora 启用自动 DKIM 和自动 DNS。','Mailnora owns the private keys. Pairing allows selector TXT updates from the mail host only. A healthy TSIG row indicates local authorization. Enable automatic DKIM and DNS in Mailnora too.')+'</div></section>');
}
let mailboxes;
function mailboxText(code){
 const labels={
  mailDns:['邮件域名解析失败，请核对内网 DNS','Mail DNS lookup failed'],
  mailTls:['TLS 握手失败，请核对证书链及 Mailnora 已屏蔽 IP','TLS failed. Check the certificate chain and blocked IPs.'],
  mailConnect:['连接失败，请核对 443 端口及来源 IP','Check port 443 and the source IP'],
  mailTimeout:['邮件接口超时，请核对路由和服务状态','Mail API timed out. Check routing and service status.'],
  sigQueued:['签名待同步','Signature queued'],sigSaved:['签名已同步','Signature saved'],
  sigMissing:['等待员工首次登录建箱，请勿重复建箱','Awaiting first mailbox login'],
  sigUnbound:['等待员工通过门户登录邮箱完成绑定','Waiting for first mailbox sign-in'],
  sigReview:['核对员工身份、授权和主邮箱后重新确认','Verify identity, access and primary address'],
  sigConflict:['邮箱冻结或 ID 冲突，请人工核对，禁止自动重新关联','Check freeze and mailbox ID manually'],
  sigSource:['资料读取失败，请核对原始资料和目录权限','Review the source profile and file permissions'],
  sigInvalid:['请检查四项资料，每项最多 256 个 UTF-8 字节，不含控制字符，并核对邮件端版本','Check all four fields, 256 UTF-8 bytes each, no control characters, and server version'],
  sigForbidden:['请核对机器密钥、来源 IP 白名单及普通员工邮箱权限','Check machine credential, source IP and employee permissions'],
  sigRetry:['重试已停止，检查邮件服务和网络后点击立即同步','Retries exhausted. Check connectivity and sync manually'],
  sigFailed:['未确认保存，请检查 v0.0.11 接口、响应和证书','Save not confirmed. Check v0.0.11, response and TLS'],
  missing:['待开通','Not provisioned'],existing:['已有邮箱，待确认','Existing · confirm ownership'],linked:['已关联','Linked'],frozen:['已冻结','Frozen'],
  busy:['同步中，请稍后重试','Sync in progress. Try again shortly.'],address:['主邮箱域名或地址不符','Check primary email domain and address'],
  domain:['未找到主域名','Primary domain not found'],protected:['受保护或自定义权限账号','Protected or custom permissions'],
  changed:['身份或邮箱已变更，请核查','Identity or mailbox changed. Review required.'],conflict:['已有其他关联，请核查','Conflicting link'],
  access:['未启用或未获邮件授权','Disabled or missing mail access'],unverified:['请先验证员工邮箱','Verify employee email first'],
  credentials:['请检查服务凭据及权限','Check service credentials and permissions'],quota:['请输入 1 至 1048576 MiB','Enter 1–1048576 MiB'],
  unsupported:['请核对 Mailnora 管理接口版本','Check Mailnora API version'],limited:['接口限流，稍后重试','Rate limited. Retry later.'],sso:['邮件统一登录不可用','Mail SSO unavailable'],create:['开通失败，请检查地址与权限','Provisioning failed. Check address and permissions.'],
  update:['变更未确认，请重新同步','Change unconfirmed. Sync again.'],unavailable:['连接失败，请检查邮件和身份服务','Check mail and identity services']
 };
 return ui(...(labels[code]||labels.unavailable));
}
const delegationTitle=a=>({
 request:ui('申请管理员权限','Request access'),remove:ui('申请撤销','Request revocation'),
 approve:ui('批准','Approve'),reject:ui('驳回或取消','Reject or cancel'),
 grant:ui('已授权','Granted'),revoke:ui('已撤销','Revoked')
})[a];
function delegationPanel(m){
 const d=m.delegations;if(!d)return '';
 const rows=d.entries.filter(e=>e.id===d.me||e.pending||e.grant).map(e=>{
  const p=e.pending,g=e.grant,buttons=[];
  const control=a=>btn('delegate-'+a,delegationTitle(a),e.id);
  if(p){
   if(p.actor!==d.me)buttons.push(control('approve'));
   buttons.push(control('reject'));
  }else if(g)buttons.push(control('remove'));
  else buttons.push(control('request'));
  if(g&&e.id===d.me)buttons.push('<a target="_blank" rel="noopener noreferrer" href="https://mail.'+esc(m.domain)+'/admin/">'+ui('打开 Mailnora 后台','Open Mailnora admin')+'</a>');
  return row(esc((p||g)?.username||ui('当前账号','My account'))+'<small>'+esc(e.id)+'</small>',
   tag(g&&e.inherited?ui('已继承邮箱管理权限','Inherited mail administration'):g?delegationTitle('grant'):e.revoked?ui('已单独撤销','Explicitly revoked'):ui('未授权','Not granted'),g?'good':''),
   p?delegationTitle(p.action)+' · '+esc(p.operator)+'<small>'+ui('截止 ','Expires ')+date((p.at+86400)*1000)+'</small>':'—',buttons.join(' '));
 });
 return table(ui('邮箱管理员','Mail administrators')+' · admin@'+m.domain,ui('平台账号|当前权限|待审批 / 发起人|操作','Identity|Access|Pending / requester|Actions'),rows)+
 '<details><summary>'+ui('管理员授权审计（最近 100 条）','Administrator audit (last 100)')+'</summary>'+
 table(ui('授权记录','Decisions'),ui('时间|操作人|目标账号|操作|申请编号','Time|Actor|Target|Action|Request'),d.audit.map(r=>row(date(r.at*1000),esc(r.operator),esc(r.username),delegationTitle(r.action),esc(r.request))))+'</details>';
}
function renderMailboxes(actions){
 const m=mailboxes;
 if(!m.enabled)return '<div class="notice">'+ui('尚未接入 Mailnora。请在主服务器运行安装包中的 deploy/bare-metal/configure-mailnora.sh，然后刷新。','Run deploy/bare-metal/configure-mailnora.sh on the TrustForge host, then refresh.')+'</div>';
 actions.innerHTML=!admin?'':m.scanning?tag(ui('同步中','Syncing')):btn('mailSync',ui('立即同步','Sync now'),'','primary');
 if(admin)actions.innerHTML+=btn('mailDiagnose',ui('连接诊断','Test connection'));
 const search='<form id="lookup"><input name="q" value="'+esc(query)+'" placeholder="'+ui('用户名或邮箱','Username or email')+'"><button>'+ui('查询','Search')+'</button></form>';
 const size=v=>v==null?ui('继承默认值','Inherited'):v.toLocaleString(undefined,{maximumFractionDigits:2})+' MiB';
 const body=m.rows.map(r=>{
  const u=r.employee,id=u.id,controls=[];
  if(id!==model.subject&&!m.failure){
   if(admin&&r.state==='unverified'&&!r.linked&&u.authorized)controls.push(btn('mb-verify',ui('核验邮箱','Verify email'),id));
   if(r.state==='missing')controls.push(btn('mb-create',ui('开通','Provision'),id));
   if(admin&&r.state==='existing')controls.push(btn('mb-bind',ui('关联','Link'),id));
   if(r.state==='linked')controls.push(btn('mb-quota',ui('调整容量','Quota'),id));
   if(admin&&r.state==='linked'&&u.authorized)controls.push(btn('signature',ui('签名资料','Signature profile'),id));
   if(admin&&r.signature)controls.push(btn('stopSignature',ui('停止同步','Stop sync'),id));
   if(r.linked&&r.state!=='frozen')controls.push(btn('mb-freeze',ui('冻结','Freeze'),id,'danger link'));
   if(r.state==='frozen'&&u.authorized&&u.verified&&u.email===r.address)controls.push(btn('mb-restore',ui('恢复','Restore'),id));
  }
  return row(esc(u.username)+'<small>'+esc(r.address)+'</small>',tag(u.authorized?ui('已授权','Granted'):ui('已停用或撤权','Disabled or revoked')),
   tag(mailboxText(r.state),r.state==='linked'?'good':r.state==='frozen'?'':'warn')+(r.accountId!=null?'<small>'+ui('邮箱 SSO ','Mailbox SSO ')+(r.suspended?ui('已暂停','suspended'):r.bound?ui('已绑定','bound'):ui('待绑定','pending'))+'</small>':''),
   ['existing','linked','frozen'].includes(r.state)?size(r.limit):'—',
   (controls.join(' ')||'—')+(r.signature?'<small>'+esc(mailboxText(r.signature))+'</small>':''));
 });
 return delegationPanel(m)+(m.failure?'<div class="notice">'+esc(mailboxText(m.failure))+ui('，下方数据可能已过期。','. Data may be stale.')+'</div>':'')+
  '<p>Mailnora · '+esc(m.domain)+' · '+(m.automatic?ui('自动开通','Auto-provision'):ui('手动开通','Manual provisioning'))+' · '+ui('上次扫描 ','Last scan ')+(m.last?date(m.last):'—')+'</p>'+
  table(ui('员工邮箱','Employee mailboxes'),ui('员工 / 主邮箱|应用权限|管理状态|容量|操作','Employee / address|Access|Management status|Quota|Actions'),body,search,ui('暂无结果。请检查邮件应用授权，或同步后刷新。','No matches. Check application grants or refresh after sync.'))+
  '<div class="end">'+(offset?btn('prev',ui('上一页','Previous')):'')+(m.more?btn('next',ui('下一页','Next')):'')+'</div>'+
  '<p>'+ui('已关联表示平台可管理该邮箱。员工首次统一登录时由 Mailnora 完成身份绑定。冻结限制新登录，保留邮件。','Linked means managed here. Mailnora binds the identity at first SSO sign-in. Freezing blocks new sign-ins and retains mail.')+'</p>';
}
let permissions;
function permissionRoles(u){
 const local=permissions.members.find(x=>x.id===u.id);
 return [...u.roles,...(local?.roles||[]).filter(k=>['SuperAdmin','CloudAdmin','DnsAdmin','MailboxAdmin'].includes(k)),...(local?.inherited?['Inheritance']:[])];
}
function permissionLabel(e){
 return e.role==='PasswordReset'?ui('重置密码','Password reset'):(e.grant?ui('授予','Grant'):ui('撤销','Revoke'))+' · '+esc(roles[e.role]||e.role);
}
function permissionPanel(){
 const lookup='<form id="lookup"><input name="q" aria-label="'+ui('用户名','Username')+'" value="'+esc(query)+'"><button>'+ui('查询','Search')+'</button></form>';
 const pager=()=>'<div class="end">'+(offset?btn('prev',ui('上一页','Previous')):'')+(users.more?btn('next',ui('下一页','Next')):'')+'</div>';
 if(page==='cloud')return table(ui('Nextcloud 专用登录组','Nextcloud sign-in group'),ui('账号|组成员|操作','Account|Member|Actions'),users.rows.map(u=>row(esc(u.username),u.member?ui('是','Yes'):ui('否','No'),u.id===model.subject?'—':btn('cloudAccess',u.member?ui('移出','Remove'):ui('加入','Add'),u.id))),lookup)+pager();
 const d=permissions;
 let html=admin&&d.bootstrap?'<div class="notice">'+ui('首次启用需两名平台管理员。申请人将成为超级管理员，另一人复核。','Two platform admins required. The applicant becomes the first super admin after review.')+btn('bootstrapSuper',ui('申请成为超级管理员','Request super admin'),d.me)+'</div>':'';
 if(admin)html+=table(ui('待复核 · 24 小时内有效','Pending · 24 hours'),ui('申请人|目标|操作|截止时间|复核','Applicant|Target|Change|Expires|Review'),d.pending.map(e=>row(esc(e.operator),esc(e.username),permissionLabel(e),date((e.at+86400)*1000),
  (e.actor!==d.me&&(!e.grant||e.target!==d.me)?btn('approvePermission',ui('批准','Approve'),e.request):'')+btn('rejectPermission',e.actor===d.me?ui('取消','Cancel'):ui('拒绝','Reject'),e.request,'link danger'))));
 if(admin&&d.firstPlatform)html+='<div class="notice">'+ui('首次授权时，唯一超级管理员可直接指定另一名已启用用户为首位平台管理员。已有申请请先取消。系统会检查现有管理员并记录审计。','The sole super admin can appoint the first additional platform admin once. Cancel pending requests first. Membership is checked and the grant audited.')+'</div>';
 if(admin&&!d.bootstrap)html+='<p>'+ui('超级管理员仅限一名。可为多名用户授予平台管理员权限。','One super admin is allowed. Multiple platform admins can be appointed.')+'</p>';
 if(admin)html+=table(ui('账号与直接授权','Accounts and direct grants'),ui('账号|权限|操作','Account|Permissions|Actions'),users.rows.map(u=>{
  const active=permissionRoles(u);
  return row(esc(u.username),active.map(k=>tag(roles[k])).join(' ')||roles.Employee,
    btn('permissionEdit',ui('调整权限','Change access'),u.id)+(d.firstPlatform&&u.enabled&&u.id!==d.me&&!active.includes('PlatformAdmin')?btn('firstPlatform',ui('指定首位平台管理员','Appoint first platform admin'),u.id):'')+(admin&&u.enabled&&!active.length&&u.id!==d.me?btn('resetEmployee',ui('初始化密码','Reset password'),u.id,'link danger'):''));
 }),lookup)+pager();
 const labels={initial:'首位管理员初始化',requested:'已申请',applying:'执行中',verify:'需核对',approved:'已批准',cancelled:'已取消',rejected:'已拒绝',reset:'已重置',denied:'未执行'};
 return html+table(ui('权限审计 · 最近 200 条','Permission history · latest 200'),ui('时间|操作人|账号|变更|结果|申请编号','Time|Actor|Target|Change|Result|Request'),d.audit.map(e=>row(date(e.at*1000),esc(e.operator),esc(e.username),permissionLabel(e),esc(ui(labels[e.action]||e.action,e.action)),esc(e.request))));
}
async function permissionAction(a,id){
 const u=users.rows.find(x=>x.id===id);
 if(a==='cloudAccess')return modal(ui('更新 Nextcloud 登录组','Change Nextcloud membership'),esc(u.username),ui('确认','Confirm'),async()=>{await api('admin/cloud/'+id+'?grant='+!u.member,'PUT',{})});
 if(a==='resetEmployee')return modal(ui('重置员工密码','Reset employee password'),'<p>'+ui('核实员工身份后输入账号。现有登录会话将注销，新密码只显示一次。','Verify identity and enter username. Sessions will be signed out. Password shown once.')+'</p>'+field('confirm',esc(u.username)),ui('生成临时密码','Generate temporary password'),async data=>{
  if(data.confirm!==u.username)throw Error(ui('用户名不一致','Username mismatch'));
  const result=await api('admin/users/'+id+'/reset-password','POST',{username:u.username});
  return ()=>{
   const area=document.createElement('textarea');area.readOnly=true;area.style.width='100%';area.rows=5;
   area.value=ui('账号 ','Account ')+u.username+'\n'+ui('临时密码 ','Temporary password ')+result.temporaryPassword+'\n'+ui('请登录工作台并立即修改密码。','Sign in to the workspace and change your password.');
   $('#fields').replaceChildren(document.createTextNode(ui('仅通过可信渠道私发本人，关闭后无法查看。','Send privately. Cannot be retrieved after closing.')),area);area.select();
   $('dialog').onclose=()=>{$('#fields').replaceChildren();$('dialog').onclose=null;load().catch(e=>toast(e.message))};
  };
 });
 const zero='00000000-0000-0000-0000-000000000000';
 const submit=async body=>{await api('admin/permissions','POST',{request:zero,target:id,role:'',grant:false,...body})};
 if(a==='firstPlatform')return modal(ui('指定首位平台管理员','Appoint first platform admin'),esc(u.username)+' · '+esc(u.id)+'<p>'+ui('授予此账号平台管理及跨应用继承权限。本次无需复核，后续授权恢复双人审批。','Grant platform administration and inherited access without review once. Further grants require review.')+'</p>',ui('确认授权','Confirm grant'),()=>submit({action:'first-platform',role:'PlatformAdmin',grant:true}));
 if(a==='bootstrapSuper')return modal(roles.SuperAdmin,ui('申请本人接管统一授权管理，需另一名平台管理员确认。','Request unified permissions management for yourself. Requires a second platform administrator.'),ui('申请','Request'),()=>submit({action:'request',role:'SuperAdmin',grant:true}));
 if(a==='permissionEdit'){
  const active=permissionRoles(u);
  const options=Object.fromEntries(['Auditor','CertificateOperator','MailboxAdmin','DnsAdmin','CloudAdmin','PlatformAdmin','Inheritance','SuperAdmin'].filter(role=>{
   const owner=active.includes('SuperAdmin');
   if(role==='SuperAdmin')return owner&&permissions.members.filter(m=>m.roles.includes('SuperAdmin')).length>1;
   return !owner||!['PlatformAdmin','Inheritance','MailboxAdmin'].includes(role);
  }).map(role=>[role,permissionLabel({role,grant:!active.includes(role)})]));
  return modal(esc(u.username),select('role',ui('权限变更','Change'),options,'Auditor')+'<p>'+ui('申请人不能自批。超级管理员发起撤销时，由另一名平台管理员复核。被撤权人可以确认本人降权，也可以主动申请降权，由超级管理员批准。','Two people required, including a super admin. Another platform admin may review a revocation initiated by the super admin. Affected admins may confirm their own demotion or request it for super admin review.')+'</p>',ui('提交申请','Request'),data=>submit({action:'request',role:data.role,grant:!active.includes(data.role)}));
 }
 const e=permissions.pending.find(x=>x.request===id);
 return modal(permissionLabel(e),esc(e.username)+' · '+esc(e.target),a==='approvePermission'?ui('批准','Approve'):ui('拒绝或取消','Reject or cancel'),()=>submit({action:a==='approvePermission'?'approve':'reject',request:id,target:e.target}));
}
function mailboxCell(u){
 const names={
  off:ui('未授权','Not granted'),lost:ui('授权异常','Access missing'),role:ui('角色未生效','Role missing'),
  alternate:ui('其他授权来源','Other grant'),group:ui('请核对专用组','Check mail group'),
  ready:ui('正常','Active'),binding:ui('待首次登录','Awaiting sign-in'),pending:ui('同步中','Syncing'),
  frozen:ui('已冻结','Frozen'),disabled:ui('账号停用','Disabled'),verify:ui('待核实归属','Verify address'),
  missing:ui('待开通','Not provisioned'),unknown:ui('同步异常','Sync unavailable'),review:ui('待人工核对','Review required')
 };
 if(!u.mailbox)return '—';
 if(u.mailProtection==='super'&&['off','lost'].includes(u.mailbox))return tag(u.mailbox==='off'?ui('未开通个人邮箱','No personal mailbox'):names.lost);
 if(u.mailProtection&&['off','lost'].includes(u.mailbox))return tag(names[u.mailbox])+' '+ui('请由超级管理员核对','Ask a super admin to review');
 const action=u.enabled&&u.id!==model.subject&&['off','lost'].includes(u.mailbox);
 return tag(names[u.mailbox]||names.review,u.mailbox==='ready'?'good':['role','group','lost','review','unknown'].includes(u.mailbox)?'bad':'')+
  (action?btn('repairMailbox',u.mailbox==='off'?ui('授权邮箱','Grant access'):ui('一键修复','Repair'),u.id):'');
}
function render(){
 if(workspace&&['desk','profile'].includes(page))return;
 const main=$('#content'), actions=$('#actions');
 let html=!model.worker&&['home','cert','renew'].includes(page)?ui('<div class="notice">证书任务处理器未启用，新任务将等待处理。</div>','<div class="notice">Certificate worker disabled. New jobs will remain queued.</div>'):'';
 const search=ui('<input id="filter" type="search" placeholder="搜索名称、域名、地址、负责人或环境" aria-label="筛选列表">','<input id="filter" type="search" placeholder="Search by name, domain, address, owner or environment" aria-label="Filter list">');
 if(page==='mailsecurity'){actions.innerHTML=btn('scanMailSecurity',ui('立即检查','Check now'),'','primary');html+=mailReport();}
 if(page==='alerts'&&admin)html+=mailReport(true);
 if(page==='mailboxes')html+=renderMailboxes(actions);
 if(page==='alerts')html+=table(ui('证书告警','Certificate alerts'),ui('发生时间|服务|级别 / 阶段|摘要|投递 / 尝试次数','Occurred|Service|Severity / stage|Summary|Delivery / attempts'),activity.map(x=>row(
  date(x.occurredAt),esc(services.find(s=>s.id===x.serviceId)?.name||x.serviceId),
  esc(x.severity+' · '+x.stage),esc(x.summary),tag(delivery[x.deliveryState]||x.deliveryState,x.deliveryState==='Delivered'?'good':'warn')+' × '+x.attemptCount)),search);
 if(page==='audit'){
  actions.innerHTML=btn('exportAudit',ui('导出 JSON','Export JSON'),'','primary');
  html+=table(ui('证书操作记录','Certificate activity'),ui('类型|服务|编号|详情','Type|Service|ID|Details'),[
   [ui('签发任务','Jobs'),activity.jobs],[ui('部署版本','Deployment'),activity.deploymentVersions],[ui('吊销记录','Revocation'),activity.revocations]
  ].flatMap(([type,items])=>items.map(x=>row(type,esc(services.find(s=>s.id===x.serviceId)?.name||x.serviceId),esc(x.id),
   ui('<details><summary>查看记录</summary><pre>','<details><summary>View records</summary><pre>')+esc(JSON.stringify(x,null,2))+'</pre></details>'))),search);
 }
 if(page==='recovery')html+=recoveryPanel(actions);
 if(page==='databases')html+=databasePanel(dbReport);
 if(page==='endpoints')html+=endpointPanel(actions,search);
 if(page==='ca')html+=setupWizard()+rotationPanel()+caPanel(actions);
 if(admin&&page==='endpoints')html+=btn('go',ui('首次部署向导','First deployment'),'ca');
 if(page==='alerts'){
  html=rotationPanel()+html;
  if(admin)actions.innerHTML=btn('smtpTest',workspace.t('发送测试邮件','Send test email'))+btn('smtp',workspace.t('邮件通知设置','Email settings'),'','primary');
 }
 if(page==='health')html+=healthPanel(actions,search);
 if(['home','cert'].includes(page)){
  if(operator)actions.innerHTML=btn('issue',ui('＋ 申请证书','+ Request certificate'),'','primary');
  if(page==='home'){
   actions.innerHTML+=btn('go',ui('证书健康检查','Certificate health'),'health');
   const risks=certs.filter(c=>!archived(c.serviceId)&&certStatus(c)[1]!=='good').length;
   html+='<div class="metrics">'+[['server',ui('托管服务','Managed services'),currentServices().length,ui('按部署目标统计','By deployment target')],['cert',ui('已部署证书','Deployed certificates'),certs.filter(c=>!archived(c.serviceId)).length,ui('当前部署版本','Current deployments')],['renew',ui('自动续期','Renewal'),services.filter(s=>s.enabled&&s.renewalEnabled).length,ui('已启用的服务','Enabled services')],['jobs',ui('需要关注','Needs attention'),risks,ui('临近到期、过期或吊销','Expiring, expired or revoked')]].map(([k,t,n,h])=>'<div class="metric">'+icon(k)+t+'<b>'+n+'</b><small>'+h+'</small></div>').join('')+'</div>';
  }
  if(page==='cert'&&model.inventory.archives?.some(a=>a.retired))
   html+=btn('toggleRetired',showRetiredCertificates?ui('隐藏已退役服务','Hide retired services'):ui('显示已退役服务','Show retired services'));
  const list=(page==='home'?currentServices():certificateServices()).map(s=>[s,certs.find(c=>c.serviceId===s.id)]).sort((a,b)=>(Date.parse(a[1]?.certificateNotAfter)||0)-(Date.parse(b[1]?.certificateNotAfter)||0));
  html+=table(page==='home'?ui('证书概况','Certificate overview'):ui('全部证书','All certificates'),ui('服务 / 域名|状态|到期时间|自动续期|操作','Service / domain|Status|Expires|Renewal|Actions'),(page==='home'?list.slice(0,5):list).map(([s,c])=>
   row(nameOf(s)+(archived(s.id)?tag(archived(s.id).retired?ui('已退役','Retired'):ui('已归档','Archived')):''),tag(...certStatus(c)),date(c?.certificateNotAfter),s.enabled&&s.renewalEnabled?ui('已开启','On'):ui('已关闭','Off'),
    (c?btn('details',ui('详情','Details'),s.id)+btn('download',ui('下载','Download'),c.jobId):'')+(operator&&s.enabled?btn('issue',c?ui('重新申请','Reissue'):ui('申请','Request'),s.id):'')+
    (admin&&c&&!c.revocation?btn('revoke',ui('吊销','Revoke'),s.id,'link danger'):''))),page==='home'?btn('go',ui('全部证书 →','All certificates →'),'cert'):search,ui('暂无托管服务，请先在服务器管理中登记服务','No managed services. Register a service under Servers.'));
 }
 if(['home','jobs','renew'].includes(page)){
  const failed=services.filter(s=>s.enabled&&s.renewalEnabled).filter(s=>{
   const j=jobs.find(x=>x.serviceId===s.id);
   return j?.automatic&&['Failed','FailedRolledBack','RollbackFailed'].includes(j.state);
  });
  if(failed.length)html+=ui('<div role="alert" class="notice">自动续期失败，等待重试。请检查签发任务和部署状态。','<div role="alert" class="notice">Renewal failed. A retry is pending. Check jobs and deployment status.')+failed.map(s=>esc(s.name)).join('、')+'</div>';
 }
 if(['home','jobs'].includes(page))html+=table(ui('签发任务','Jobs'),ui('服务|开始时间|进度|任务编号','Service|Started|Progress|Job ID'),(page==='home'?jobs.slice(0,4):jobs).map(j=>row(
  esc(services.find(s=>s.id===j.serviceId)?.name||j.serviceId),date(j.createdAt),tag(states[j.state]||j.state,!j.finishedAt?'warn':j.state==='Succeeded'?'good':'bad')+
  '<small>'+esc(j.failureStage)+' '+esc(j.failureSummary)+'</small>',esc(j.id))),page==='home'?btn('go',ui('全部任务 →','All jobs →'),'jobs'):search);
 if(page==='renew')html+=table(ui('续期策略','Renewal policies'),ui('服务|服务状态|自动续期|提前时间|操作','Service|Service status|Renewal|Lead time|Actions'),currentServices().map(s=>row(nameOf(s),s.enabled?ui('已启用','Enabled'):ui('已停用','Disabled'),tag(s.renewalEnabled?ui('已开启','On'):ui('已关闭','Off'),s.renewalEnabled?'good':''),minutes(s)%1440===0?minutes(s)/1440+ui(' 天',' days'):minutes(s)+ui(' 分钟',' minutes'),operator?btn('settings',ui('调整策略','Edit policy'),s.id):ui('只读','Read only'))),search);
 if(page==='server'){
  actions.innerHTML=(admin?btn('go',ui('扫描关联','Scan dependencies'),'server')+(resourceScan?btn('batchArchive',ui('批量归档','Archive in bulk'))+btn('primaryMove',ui('平台 IP 迁移','Migrate platform IP')):'')+btn('dnsSetup',ui('配置内网 DNS','Configure internal DNS'))+btn('httpsCheck',ui('双向验证','Two-way checks'))+btn('enroll',ui('＋ 一键接入','+ Connect server'),'','primary'):'')+
    (operator?btn('create',ui('手动登记','Register manually')):'');
  if(admin)html+='<section class="panel"><div class="bar"><h2>'+ui('新服务器接入向导','New server setup')+'</h2></div><div class="notice">'+
  ui('① 目标机需安装 openssh-server、sudo、python3、openssl、iproute2 和 ca-certificates。启用独立 Nginx 或 Apache 站点，server_name 或 ServerName 要与申请域名一致。允许主服务器访问 SSH 和 443 端口。','1. Install openssh-server, sudo, python3, openssl, iproute2 and ca-certificates. Enable a dedicated Nginx or Apache site matching the domain. Allow SSH and HTTPS from this server.')+
  '<br>'+ui('② 在目标机控制台运行以下命令，复制 SHA256 指纹。请使用本机 DNS 解析内网域名。','2. Run on the target console and copy the SHA256 fingerprint. Configure internal DNS.')+
  '<pre>ssh-keygen -E sha256 -lf /etc/ssh/ssh_host_ed25519_key.pub</pre>'+
  ui('③ 支持密码登录时选「一键接入」。仅密钥登录时选「生成接入文件」，在目标机安装后检查连接，再到证书管理申请签发。','3. Use Connect server with SSH passwords. For key-only SSH, generate a setup file, install it on the target, test the connection and request issuance in Certificates.')+
  '<br>'+ui('Mailnora 等自带 HTTPS 的应用请使用专用流程或手动登记，先确认服务的证书路径、读取权限、重载和验证方式。','For applications with built-in HTTPS such as Mailnora, use their dedicated setup or manual registration. Check certificate paths, permissions, reload and health checks first.')+
  '</div>'+btn('offlineEnroll',ui('生成接入文件','Generate setup file'),'','primary')+'</section>';
  if(admin&&resourceScan){
   const faults=currentServices().filter(s=>['missing','mismatch','complex','shared','manual'].includes(resource(s.id)?.status));
   if(faults.length)html+=table(ui('关联异常与待核对项','Issues and items to review'),ui('服务 / 域名|登记地址|当前解析|检查结果|处理','Service / domain|Registered address|Current DNS|Result|Resolution'),faults.map(s=>{
    const x=resource(s.id);
    return row(nameOf(s),esc(s.host),esc(x.value||'—'),tag(stateLabels[x.status],'warn'),
     x.busy?ui('任务执行中','Job running'):x.status==='missing'?btn('life-repair',ui('一键修复','Repair'),s.id):x.status==='mismatch'?btn('life-realign',ui('修复解析','Repair DNS'),s.id)+btn('life-move',ui('变更 IP','Change IP'),s.id):ui('请核对 DNS 和证书范围','Check DNS and certificate coverage'))
   }));
  }
  html+=table(ui('部署目标','Deployment targets'),ui('服务 / 域名|SSH 地址|负责人 / 环境|状态|操作','Service / domain|SSH address|Owner / environment|Status|Actions'),currentServices().map(s=>row(nameOf(s),esc(s.host)+':'+s.port,esc(s.owner)+'<small>'+esc(s.environment)+'</small>',tag(s.enabled?ui('已启用','Enabled'):ui('已停用','Disabled'),s.enabled?'good':''),btn('config',ui('部署配置','Deployment settings'),s.id)+(operator?btn('connect',ui('检查连接','Test connection'),s.id)+btn('edit',ui('编辑','Edit'),s.id):'')+
   (admin&&['ok','missing','mismatch'].includes(resource(s.id)?.status)?btn('life-move',ui('变更 IP','Change IP'),s.id)+btn('life-archive',ui('下线归档','Archive'),s.id,'link danger'):''))),search);
  if(model.inventory.archives?.length)html+=table(ui('归档与退役','Archived and retired services'),ui('服务 / 域名|归档时间|原续期策略|状态|操作','Service / domain|Archived at|Previous renewal policy|Status|Actions'),services.filter(s=>archived(s.id)).map(s=>{
   const item=archived(s.id),x=resource(s.id);
   return row(nameOf(s),date(item.archivedAt),item.renew?ui('开启','On'):ui('关闭','Off'),tag(item.retired?ui('已退役','Retired'):ui('已归档','Archived')),
    !admin||item.retired||!x?'—':btn('life-restore',ui('恢复服务','Restore service'),s.id)+(x.needsRevocation?btn('revoke',ui('吊销证书','Revoke certificate'),s.id,'link danger'):btn('life-retire',ui('永久退役','Retire permanently'),s.id,'link danger')))
  }));
  if(admin&&resourceScan?.events.length)html+=table(ui('最近生命周期操作','Recent lifecycle activity'),ui('时间|操作|内容|操作人','Time|Actions|Details|Actor'),resourceScan.events.map(e=>row(date(e.occurredAt),esc(operations[e.operation]||e.operation),esc(e.detail),esc(e.actor))));
 }
 if(admin&&['jobs','server'].includes(page)&&model.checks?.length){
  const label=id=>id?services.find(s=>s.id===id)?.name||id:ui('主机 API','Host API');
  const result=(from,to,path,value)=>esc(label(from))+' → '+esc(label(to))+'<small>'+esc(path)+'</small>'+
    tag(value==='等待签发'?ui('等待签发','Awaiting issuance'):value,value.startsWith('OK ')?'good':value==='等待签发'?'warn':'bad');
  html+=table(ui('双向 HTTPS 验证','Two-way HTTPS checks'),ui('接入机访问对端|对端访问接入机|检查时间|操作','New server to peer|Peer to new server|Checked|Actions'),model.checks.map(r=>row(
    result(r.pair.serviceId,r.pair.peerId,r.pair.peerPath,r.forward),
    result(r.pair.peerId,r.pair.serviceId,r.pair.path,r.reverse),
    r.checkedAt?date(r.checkedAt):ui('签发后自动验证','Verify after issuance'),r.checkedAt?btn('httpsCheck',ui('重新验证','Verify again'),r.pair.serviceId):'')));
 }
 if(page==='dns'){
  if(dnsStats){
   const s=dnsStats,percent=n=>s.totalQueries?(100*n/s.totalQueries).toFixed(2)+'%':'—';
   html+=ui('<h2>本机 DNS · 近一小时</h2><div class="metrics">','<h2>Local DNS · last hour</h2><div class="metrics">')+[
    [ui('查询总量','Queries'),s.totalQueries,ui('服务器失败','Server failures'),s.totalServerFailure],[ui('成功率','Success rate'),percent(s.totalNoError),ui('域名不存在','NXDOMAIN'),s.totalNxDomain],
    [ui('缓存命中率','Cache hit rate'),percent(s.totalCached),ui('当前缓存条目','Cached entries'),s.cachedEntries],[ui('活跃客户端','Active clients'),s.totalClients,ui('已拦截','Blocked'),s.totalBlocked]
   ].map(([label,n,detail,count])=>'<div class="metric">'+label+'<b>'+esc(n)+'</b><small>'+detail+' · '+esc(count)+'</small></div>').join('')+'</div>';
  }
  actions.innerHTML=(admin?btn('newZone',ui('＋ 新增域名区域','+ Add zone'),'',zone?'':'primary'):'')+(zone?btn('add',ui('＋ 添加域名记录','+ Add record'),'','primary'):'');
  html+=zone?ui('<p>添加子域名时只填主机名，例如填写 nas 即可创建 nas.','<p>Enter just the host name. For example, nas creates nas.')+esc(zone)+ui('。管理其他独立域名，请新增域名区域。</p>','. Add a zone for another domain.</p>'):ui('<p>请先新增域名区域。</p>','<p>Add a DNS zone first.</p>');
  html+=table(zone||ui('未配置授权区域','No authorized zone'),ui('域名|类型|记录值|TTL（秒）|操作','Domain|Type|Value|TTL (seconds)|Actions'),records.map((r,i)=>row(esc(r.name),tag(r.type),dnsValue(r),r.ttl,r.locked?ui('受保护','Protected'):btn('update',ui('编辑','Edit'),i)+btn('delete',ui('删除','Delete'),i,'link danger'))),ui('<select id="zone" aria-label="解析区域">','<select id="zone" aria-label="DNS zones">')+model.zones.map(z=>'<option '+(z===zone?'selected':'')+'>'+esc(z)+'</option>').join('')+'</select>'+search);
 }
 if(page==='permissions'||page==='cloud')html+=permissionPanel();
 if(page==='users'){
  actions.innerHTML=(users.managed?btn('team',ui('＋ 新增用户组','+ Add group')):'')+btn('newuser',ui('＋ 新增用户','+ Add user'),'','primary');
  html+=ui('<p>身份服务　','<p>Identity provider  ')+esc(users.issuer)+'　'+tag(users.sso?ui('已配置单点登录入口','Single sign-on configured'):ui('密码登录','Password sign-in'))+'</p>';
  if(users.managed){
   html+=table(ui('用户组与应用授权','Groups and application access'),ui('用户组|允许登录的应用|操作','Group|Allowed applications|Actions'),users.teams.map(t=>row(esc(teamName(t)),
    t.apps.map(k=>tag(applications[k],'good')).join(' ')||ui('未授权','No access'),btn('appgrant',ui('调整授权','Edit access'),t.id)+(t.reserved?tag(ui('系统组','System group')):btn('removeTeam',workspace?.t('移除','Remove')||ui('移除','Remove'),t.id,'danger')))));
   html+=ui('<p>同一用户可加入多个组，权限合并生效。应用还需完成各自的 OIDC 配置。移除授权后，已登录的应用会话可能继续有效。</p>','<p>Memberships combine permissions. Each application requires OIDC configuration. Existing sessions may remain valid after access is removed.</p>');
  }else html+=ui('<div class="notice">尚未初始化应用授权，请按操作文档运行 setup-identity.py。</div>','<div class="notice">Run setup-identity.py as described in the operations guide to initialize application access.</div>');
  if(model.roles.includes('SuperAdmin'))html+='<div class="notice">'+ui('超级管理员默认继承邮箱管理权限，无需加入员工邮箱组。单独撤销的授权需重新审批。','Super admins inherit mail administration without joining the employee mail group. Explicit revocations require reapproval.')+' '+btn('go',ui('企业邮箱管理','Enterprise mail'),'mailboxes')+'</div>';
  html+=table(ui('Keycloak 用户','Keycloak users'),ui('用户名|状态|个人邮箱状态|用户组|平台角色|操作','Username|Status|Personal mailbox|Group|Platform roles|Actions'),users.rows.map(u=>row(esc(u.username),tag(u.enabled?ui('已启用','Enabled'):ui('已停用','Disabled'),u.enabled?'good':''),
   mailboxCell(u),users.teams.filter(t=>u.groups.includes(t.id)).map(t=>tag(teamName(t))).join(' ')||'—',(u.mailProtection==='super'?tag(roles.SuperAdmin,'good'):'')+u.roles.map(r=>tag(roles[r])).join(' ')||ui('未分配','Unassigned'),
   u.id===model.subject?ui('当前账号 · 请另一管理员改名','Your account · another admin can rename it'):btn('renameUser',ui('改登录名','Rename'),u.id)+(u.enabled&&!u.onboardingComplete?btn('onboard',workspace?.t('入职通知','Onboarding')||ui('入职通知','Onboarding'),u.id):'')+(users.teams.length?btn('member',ui('调整组','Edit groups'),u.id):'')+btn('grant',ui('调整角色','Edit roles'),u.id)+btn('toggle',u.enabled?ui('停用','Disable'):ui('启用','Enable'),u.id)+(!u.enabled?btn('deleteUser',ui('删除','Delete'),u.id,'danger link'):''))),ui('<form id="lookup"><input name="q" placeholder="搜索用户" value="','<form id="lookup"><input name="q" placeholder="Search users" value="')+esc(query)+ui('"><button>查询</button></form>','"><button>Search</button></form>'))+
   '<div class="end">'+(offset?btn('prev',ui('上一页','Previous')):'')+(users.more?btn('next',ui('下一页','Next')):'')+'</div>';
  html+=ui('<p>平台管理员可管理全部功能。证书操作员可管理服务器、签发和续期。审计员可查看服务、任务并下载公开证书。角色变更在访问令牌更新后生效。</p>','<p>Platform administrators have full access. Certificate operators manage servers, issuance and renewal. Auditors can view services and jobs and download public certificates. Role changes take effect when access tokens refresh.</p>');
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
 form.querySelector('output').textContent='';save.hidden=!run;save.textContent=submit||'';$('#cancel').textContent=run?ui('取消','Cancel'):ui('关闭','Close');
 form.onsubmit=async e=>{
  e.preventDefault();if(!run||save.disabled)return;
  save.disabled=true;$('#cancel').disabled=$('#close').disabled=true;
  try{
   const message=await run(Object.fromEntries(new FormData(form)));
   if(typeof message==='function'){
    form.onsubmit=null;save.hidden=true;$('#cancel').textContent=ui('关闭','Close');
    message();return;
   }
   dialog.close();toast(message||ui('已保存','Saved'));await load().catch(e=>toast(e.message));
  }catch(err){form.querySelector('output').textContent=err.message;if(!dialog.open)toast(err.message)}
  finally{save.disabled=false;$('#close').disabled=$('#cancel').disabled=false}
 };
 dialog.oncancel=e=>{if(save.disabled)e.preventDefault()};
 dialog.onclose=()=>{$('#fields').replaceChildren();form.onsubmit=null;if(!save.disabled&&session&&jobs.some(j=>!j.finishedAt))$('#reload').click()};
 dialog.showModal();
}
$('#cancel').onclick=$('#close').onclick=()=>$('dialog').close();
const healthPaths={get '/'(){return ui('按服务域名识别，其他站点使用 /','Detect by hostname, otherwise /')},'/api/sso':'Mailnora /api/sso','/healthcheck':'Office /healthcheck','/status.php':'Nextcloud /status.php','/health/ready':'TrustForge /health/ready'};
function peerFields(pair={}){
 const peers=services.filter(s=>s.enabled&&s.sans.length===1&&model.zones.some(z=>s.sans[0].endsWith('.'+z))&&
  /^(10\.|172\.(1[6-9]|2\d|3[01])\.|192\.168\.)/.test(s.host)&&!model.dnsServers.includes(s.host));
 const choices=Object.fromEntries(peers.map(s=>[s.id,s.name+' · '+s.sans[0]]));
 return (pair.serviceId?select('serviceId',ui('接入机','Target'),choices,pair.serviceId)+select('dns',ui('主机 API 地址','Host API address'),Object.fromEntries(model.dnsServers.map(ip=>[ip,ip])),pair.dns):'')+
  select('path',ui('接入机检查路径','Target check path'),healthPaths,pair.path||'/')+
  select('peerId',ui('双向验证对端','Peer server'),{local:ui('主机 API','Host API'),...choices},pair.peerId||'local')+
  select('peerPath',ui('对端检查路径','Peer check path'),healthPaths,pair.peerPath||'/health/ready');
}
function wirePeer(){
 const form=$('#edit').elements;
 form.peerId.onchange=()=>{form.peerPath.value=form.peerId.value==='local'?'/health/ready':'/'};
}
function verifyForm(id){
 const pair=model.checks.find(r=>r.pair.serviceId===id)?.pair||{serviceId:id||'choose'};
 modal(ui('双向 HTTPS 验证','Two-way HTTPS checks'),ui('<p>两端分别验证 DNS、系统根 CA、证书域名和 HTTP 响应。不会修改证书或站点。</p><div class="grid">','<p>Both sides verify DNS, system root trust, certificate names and HTTP responses. Sites and certificates remain unchanged.</p><div class="grid">')+peerFields(pair)+'</div>',ui('开始验证','Start checks'),async d=>{
  if(!d.serviceId||d.serviceId===d.peerId)throw Error(ui('请选择两台不同的服务器','Select two different servers'));
  const r=await api('admin/https-check','POST',{...d,peerId:d.peerId==='local'?null:d.peerId});
  return ui('正向 ','Forward ')+r.forward+ui(' · 反向 ',' · Reverse ')+r.reverse;
 });
 wirePeer();
}
function offlineEnroll(){
 if(location.protocol!=='https:'||!model.worker||!model.caFingerprint||!model.dnsServers?.length||!model.zones?.length)
  return toast(ui('请先检查 HTTPS、证书任务处理器、根 CA 和授权 DNS 区域','Check HTTPS, certificate worker, root CA and DNS zones'));
 const html='<p>'+ui('确认后将登记服务、核对或创建 A 记录，并下载包含部署公钥和根 CA 的专用文件。不会自动签发。重复下载请填相同参数。','Registers the service, checks or creates the A record and downloads the public deployment key and root CA in one file. Issuance is separate. Use identical values to retry.')+'</p><div class="grid">'+
 field('name',ui('服务名称','Service name'))+field('domain',ui('站点完整域名','Site domain'),'','text','required placeholder="app.'+esc(model.zones[0])+'"')+
 field('host',ui('内网 IPv4','Internal IPv4'))+field('port',ui('SSH 端口','SSH port'),22,'number','required min="1" max="65535"')+
 select('offlineWeb',ui('运行中的站点','Active site'),{nginx:'Nginx',apache2:'Apache2'},'nginx')+
 select('dns',ui('内网 DNS','Internal DNS'),Object.fromEntries(model.dnsServers.map(x=>[x,x])),model.dnsServers[0])+
 field('remote',ui('目标机登录名（仅用于生成命令）','SSH user for instructions only'),'','text','required pattern="[a-z_][a-z0-9_]{0,31}"')+
 field('fingerprint',ui('ED25519 主机指纹','ED25519 host fingerprint'),'','text','required placeholder="SHA256:…"')+
 '</div><p>'+ui('请与主服务器核对根 CA 指纹，安装会将此 CA 加入目标机系统信任库。','Confirm the root CA fingerprint with the primary server. The installer adds it to system trust.')+'</p><code class="wrap">'+esc(model.caFingerprint)+'</code>';
 return modal(ui('密钥登录服务器接入','Key-only server setup'),html,ui('登记并下载','Register and download'),async d=>{
  const {remote,...input}=d;
  const r=await api('admin/enroll','POST',{...input,port:+input.port,username:'',password:'',trustCa:true,caFingerprint:model.caFingerprint,fingerprint:input.fingerprint.trim()});
  const file='trustforge-'+r.serviceId+'.py';
  saveFile(new Blob([r.script],{type:'application/octet-stream'}),file);
  return ()=>{
   const target=remote+'@'+d.host;
   const lines=['scp -P '+Number(d.port)+' '+file+' '+target+':~/','ssh -p '+Number(d.port)+' '+target];
   $('#fields').innerHTML='<p>'+ui('在下载目录运行，连接时核对 SSH 指纹。','Run from Downloads. Verify the SSH fingerprint.')+'</p><pre class="wrap">'+esc(lines.join('\n'))+'</pre><p>'+ui('登录目标机后校验文件并安装。','Verify and install on the target.')+'</p><pre class="wrap">'+esc("echo '"+r.sha256+"  "+file+"' | sha256sum -c - && sudo python3 -I "+file)+'</pre><p>'+ui('出现 ok 后，关闭本窗口，点击服务对应的「检查连接」，通过后进入「证书管理」申请签发。','After ok, close this dialog, test the connection and request issuance in Certificates.')+'</p>';
   $('dialog').onclose=()=>{$('dialog').onclose=null;load().catch(e=>toast(e.message))};
  };
 });
}
function enrollForm(dnsOnly){
 if(location.protocol!=='https:'&&!['localhost','127.0.0.1'].includes(location.hostname))
  return toast(ui('请使用 HTTPS 打开管理后台，以保护 SSH 登录凭据','Open the console over HTTPS to protect SSH credentials'));
 if(!model.dnsServers?.length||!model.zones.length)return toast(ui('未检测到主机内网 IP 或 DNS 授权区域','Internal IP or authorized zone not detected'));
 if(!dnsOnly&&!model.worker)return toast(ui('请先启用证书任务处理器','Enable the certificate worker first'));
 const zones=model.zones.map(esc).join('、');
 const tip=dnsOnly?ui('修复子服务器的内网解析和根 CA 信任，不重新签发站点证书。验证域名填需要访问的另一台服务器的完整域名。','Repair internal DNS and root trust on the target without reissuing certificates. Enter the full domain of the other server to verify.'):
  ui('自动识别 Apache 或 Nginx，创建或核对 A 记录，配置目标机 DNS，安装助手并申请证书。请确保已有独立的同名站点。正式证书就绪后才切换站点配置。','Detect Apache or Nginx, verify or add the A record, configure target DNS, install the helper and request a certificate. A separate site for this domain must already exist. Site configuration changes only after issuance.');
 const fingerprint=field('fingerprint',ui('目标机 ED25519 主机指纹','Target ED25519 host fingerprint'),'','text','required placeholder="SHA256:…" pattern="SHA256:[A-Za-z0-9+\\/]{43}"');
 const html='<p>'+tip+'</p><div class="grid">'+
   (dnsOnly?'':field('name',ui('服务名称','Service name'),'','text','required maxlength="128"'))+
   field('host',ui('目标服务器内网 IPv4','Target internal IPv4'))+field('port',ui('SSH 端口','SSH port'),22,'number','required min="1" max="65535"')+
   select('dns',ui('主机端 DNS','Host DNS'),Object.fromEntries(model.dnsServers.map(ip=>[ip,ip])),model.dnsServers[0])+
   field('domain',dnsOnly?ui('验证域名','Validating domain'):ui('站点完整域名','Fully qualified site domain'),'','text',ui('required placeholder="例如 app.','required placeholder="Example: app.')+esc(model.zones[0])+'"')+
   field('username',ui('SSH 用户（可 sudo）','SSH user with sudo access'),'','text','required autocomplete="off"')+
   field('password',ui('SSH 密码','SSH password'),'','password','required autocomplete="new-password"')+
   field('sudoPassword',ui('sudo 密码（默认同 SSH）','sudo password (defaults to SSH password)'),'','password','autocomplete="new-password"')+
   (dnsOnly?select('trustCa',ui('目标机系统信任库','Target trust store'),{'no':ui('保持现状','Keep current settings'),'yes':ui('校验并安装本机根 CA','Verify and install this root CA')},'yes'):peerFields())+
   '</div>'+fingerprint+ui('<small>在目标机执行 ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub，复制 SHA256 部分。</small>','<small>Run ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub on the target and copy the SHA256 value.</small>')+
   ui('<p>主机根 CA · SHA-256</p><code class="wrap">','<p>Host root CA · SHA-256</p><code class="wrap">')+esc(model.caFingerprint?.match(/../g).join(':')||ui('根证书不可用','Root certificate unavailable'))+'</code>'+
   ui('<p>请与主机控制台的指纹比对。提交即确认信任该根 CA，将写入目标系统信任库。','<p>Compare with the host console fingerprint. Submitting trusts this root CA and installs it on the target.')+(dnsOnly?ui('选择保持现状可跳过安装。','Keep current settings to skip installation.'):ui('签发后自动执行双向 HTTPS 验证。','Run two-way HTTPS checks after issuance.'))+'</p>'+
   ui('<p>授权区域　','<p>Authorized zone  ')+zones+ui('。仅使用本次提供的密码完成接入，不保存密码。DNS 使用 systemd-resolved。</p>','. Passwords are used for this connection only and are never saved. DNS uses systemd-resolved.</p>');
 modal(dnsOnly?ui('配置内网 DNS','Configure internal DNS'):ui('一键接入服务器','Connect server'),html,dnsOnly?ui('配置并验证','Configure and verify'):ui('接入并申请证书','Connect and request certificate'),async d=>{
   const save=$('#save'),label=save.textContent;
   save.textContent=dnsOnly?ui('正在验证…','Verifying…'):ui('正在接入…','Connecting…');
   try{
    const trustCa=!dnsOnly||d.trustCa==='yes';
    if(trustCa&&!model.caFingerprint)throw Error(ui('无法读取主机根 CA，请先检查 CA 配置','Cannot read root CA. Check CA settings.'));
    const r=await api('admin/enroll','POST',{...d,port:+d.port,dnsOnly,trustCa,caFingerprint:model.caFingerprint,
     peerId:d.peerId==='local'?null:d.peerId,fingerprint:d.fingerprint.trim()});
    if(dnsOnly)return ui('目标机解析成功　','Target DNS verified  ')+r.domain+' → '+r.expected+(trustCa?ui(' · 根 CA 已验证',' · Root CA verified'):'');
    page='jobs';query='';
    return r.web+ui(' 已接入，签发任务　',' connected. Issuance job  ')+(states[r.state]||r.state);
   }finally{
    save.textContent=label;
    $('#fields').querySelectorAll('input[type=password]').forEach(x=>x.value='');
   }
 });
 if(!dnsOnly)wirePeer();
}
function serviceForm(){
 const fields=[['name',ui('服务名称','Service name')],['host',ui('主机名或 IP','Host or IP')],['port',ui('SSH 端口','SSH port'),22,'number'],['owner',ui('负责人','Owner')],['environment',ui('环境','Environment'),'production'],['sans',ui('域名（逗号分隔）','Domains (comma-separated)')],['hostKeyFingerprint',ui('SSH 主机指纹（SHA256）','SSH host fingerprint (SHA256)')],['sshCredentialRef',ui('SSH 凭据引用','SSH credential reference'),'secret://file//etc/trustforge/secrets/'],['base',ui('部署路径（指向 current）','Deployment path (current)'),'/etc/nginx/trustforge/site/current'],['reloadActionId',ui('重载动作','Reload action'),'nginx-reload'],['healthCheckId',ui('健康检查','Health check'),'tls-health-443'],['fileOwner',ui('私钥属主','Private key owner'),'root'],['fileGroup',ui('私钥属组','Private key group'),'root']];
 modal(ui('登记服务','Register service'),ui('<p>先在目标主机安装部署助手。登记后下载部署配置，放入目标主机再检查连接。</p><div class="grid">','<p>Install the helper on the target first. After registration download the deployment settings, place them on the target and test connectivity.</p><div class="grid">')+fields.map(f=>field(...f)).join('')+'</div>',ui('登记服务','Register service'),async d=>{
  const base=d.base.replace(/\/$/,'');delete d.base;
  const s=await api('services','POST',{...d,port:+d.port,sans:d.sans.split(/[,，]/).map(v=>v.trim()),profileId:'11111111-1111-1111-1111-111111111111',certificatePath:base+'/certificate.pem',chainPath:base+'/chain.pem',privateKeyPath:base+'/private-key.pem',remoteHelperId:'trustforge-certctl-v1',fileMode:'0600',renewalEnabled:true,renewalLeadTime:'30.00:00:00'});
  return s.name+ui(' 已登记，请下载部署配置并检查连接',' registered. Download deployment settings and test connectivity.');
 });
}
function saveFile(blob,name){
 const a=document.createElement('a');a.href=URL.createObjectURL(blob);a.download=name;a.click();setTimeout(()=>URL.revokeObjectURL(a.href),10000);
}
function lifecycleDialog(action,s,x){
 if(!x||x.busy)throw Error(ui('关联状态已变化或任务执行中，请稍后刷新','Dependencies changed or a job is running. Refresh later.'));
 const cert=certs.find(c=>c.serviceId===s.id);
 const options=action==='detach'?{detach:operations.detach,dnsOnly:ui('仅删除解析，保留服务和续期','Delete DNS only and retain service and renewal')}:
  action==='archive'&&x.status==='ok'?{archive:operations.archive,detach:operations.detach}:null;
 const hint={realign:ui('核验登记主机后，将当前解析改回登记 IP。请确认该域名未使用反向代理或负载均衡。','Verify the registered host before restoring its IP. Confirm there is no reverse proxy or load balancer.'),move:ui('请先迁移业务主机。验证新地址 SSH 指纹和助手后更新登记与唯一 A 记录。','Migrate the server first. Verify SSH fingerprint and helper at the new address before updating registration and the single A record.'),repair:ui('核对部署助手后，将使用登记地址补建 A 记录。','Verify the helper and add the missing A record using the registered address.'),restore:ui('验证原服务器后恢复服务和原续期策略，缺失的解析会补建。','Verify the original server, restore service and renewal settings and recreate missing DNS records.'),retire:ui('永久退役后不能恢复，仍保留历史。不会删除远端文件。','Retirement is permanent. History and remote files are retained.')};
 return modal(operations[action],nameOf(s)+'<p>SSH '+esc(s.host)+' · DNS '+esc(x.value||ui('缺失','Missing'))+ui(' · 续期',' · Renewal')+(s.renewalEnabled?ui('已开启','On'):ui('已关闭','Off'))+'</p>'+
  ui('<p>证书 ','<p>Certificate ')+(cert?esc(certStatus(cert)[0])+' · '+date(cert.certificateNotAfter):ui('未部署','Not deployed'))+'</p>'+
  (options?select('choice',ui('处理方式','Action'),options,action):'')+
  (action==='move'?field('address',ui('新业务 IPv4','New server IPv4'),x.status==='mismatch'?x.value:''):'')+
  '<p>'+ (hint[action]||ui('归档停止签发、续期及巡检，保留证书和历史。吊销需单独确认。','Archiving stops issuance, renewal and checks. Certificates and history are retained. Revocation requires separate confirmation.'))+'</p>'+
  (action==='repair'?'':field('confirm',ui('输入服务名称确认','Enter the service name to confirm'))),ui('确认操作','Confirm action'),async d=>{
   if(action!=='repair'&&d.confirm!==s.name)throw Error(ui('服务名称不匹配','Service name does not match'));
   if(d.choice==='dnsOnly'){
    const r=records.find(r=>r.type==='A'&&r.value===x.value&&r.name.toLowerCase()===s.sans[0].toLowerCase());
    if(!r)throw Error(ui('记录已变化','Record changed'));
    await api('admin/dns','POST',{...r,zone:x.zone,action:'delete'});return ui('已仅删除 DNS 记录','Only the DNS record was deleted');
   }
   const result=await api('admin/services/lifecycle','POST',{action:d.choice||action,id:s.id,updatedAt:s.updatedAt,expected:x.value,address:d.address,confirm:s.name});
   health.delete(s.id);return result.message;
  });
}
function welcomeDialog(user,p,result,title){
  const t=workspace?.t||((zh,en)=>zh);
  return ()=>{
   const dialog=$('dialog');
   $('#edit output').textContent='';
   const full=employeeNotice(user,p,result.temporaryPassword);
   const masked=employeeNotice(user,p,'••••••••');
   $('#edit').querySelector('h2').textContent=title+user.username;
   const access=result.mailbox==='confirmed'?t('企业邮箱登录授权已确认。','Email access verified.'):
    result.mailbox==='repaired'?t('已自动补加入组并核实邮箱登录权限。','Group membership repaired and access verified.'):
    result.mailbox?t('账号已创建，邮箱授权尚未确认。请保留本次入职通知，在用户列表核对邮箱状态。请勿重复创建账号。','Account created. Keep this notice and check email access in the user list. Do not recreate the account.'):'';
   $('#fields').innerHTML=(access?'<p role="status">'+esc(access)+'</p>':'')+(result.assigned!==false?'':ui('<p role="alert">请核对平台角色，分配未确认。</p>','<p role="alert">Role assignment unconfirmed. Check platform roles.</p>'))+
    (p?'':'<p role="alert">'+t('通用安装包未就绪，目前只能复制账号和临时密码。','Installer unavailable. Only credentials are included.')+'</p>')+
    '<p>'+t('复制内容包含临时密码，只能私发给本人。关闭后无法再次查看密码。','Includes the temporary password. Send privately to this employee. The password cannot be retrieved after closing.')+'</p>'+
    '<textarea readonly autocomplete="off" spellcheck="false" id="copyText" class="notice-text" rows="12"></textarea><div class="notice-tools">'+
    btn('copyWelcome',p?t('复制完整入职通知','Copy onboarding message'):t('复制账号和密码','Copy credentials'),'','primary')+
    btn('showTemporary',t('显示或隐藏密码','Show or hide password'))+'</div>';
   const area=$('#copyText');
   area.value=masked;
   $('#fields [data-action="showTemporary"]').onclick=()=>{area.value=area.value===masked?full:masked};
   $('#fields [data-action="copyWelcome"]').onclick=async()=>{
    try{
     await navigator.clipboard.writeText(full);
     if(area.isConnected)$('#edit output').textContent=t('已复制完整内容，请私发给本人。','Copied. Send privately to the employee.');
    }catch{
     if(!area.isConnected)return;
     area.value=full;area.select();$('#edit output').textContent=t('请按 Ctrl+C 复制完整内容。','Press Ctrl+C to copy the selected message.');
    }
   };
   dialog.onclose=()=>{$('#fields').replaceChildren();dialog.onclose=null;if(session)load().catch(e=>toast(e.message))};
  };
}
function employeeNotice(user,p,password=''){
  const t=workspace?.t||((zh,en)=>zh);
  if(!p)return t(`账号：${user.username}\n临时密码：${password}\n首次登录请修改密码。安装地址待 IT 确认。`,
   `Account: ${user.username}\nTemporary password: ${password}\nChange it on first sign-in. Contact IT for setup instructions.`);
  return t(`你好，${user.username}！你的企业办公账号已开通。\n${password?`临时密码：${password}\n首次登录请按提示设置自己的密码。`:"请使用已收到的密码登录。"}
1. 连接公司网络或 VPN，打开 http://${p.address}/ 下载 Windows 安装包。此页不输入密码。
2. 在下载目录打开 PowerShell，执行 Get-FileHash .\\TrustForge-Setup.exe -Algorithm SHA256 核对文件。无法核对或不一致请联系 IT。
${p.sha256}
3. 双击 TrustForge-Setup.exe，按提示授权。打开 ${p.portal}/ 用账号 ${user.username} 登录。出现证书警告请停止。
4. 在「企业终端」生成设备配对码，粘贴回安装窗口。请将电脑名和设备编号私发给 IT 审批，不要发送密码或配对码。
日常办公请收藏 ${p.portal}/`,
`Welcome, ${user.username}. ${password?`Temporary password: ${password}\nChoose your own password on first sign-in.`:'Use the password already provided by IT.'}
1. Connect to the company network or VPN. Download Windows Setup at http://${p.address}/ without entering credentials.
2. Verify SHA-256 before running. If unsure or different, contact IT.
${p.sha256}
3. Run TrustForge-Setup.exe. Sign in at ${p.portal}/ as ${user.username}. Stop on certificate warnings.
4. Under Enterprise endpoint generate a pairing code and paste it into Setup. Send IT your computer name and device ID privately for approval. Never share your code or password.`);
}
function dnsValue(record){
 return record.type==='MX'?'<strong>'+esc(record.preference)+'</strong> '+esc(record.value):esc(record.value);
}
async function act(a,id){
 if(['firstPlatform','permissionEdit','approvePermission','rejectPermission','bootstrapSuper','resetEmployee','cloudAccess'].includes(a))return permissionAction(a,id);
 if(a==='grant'){query=users.rows.find(x=>x.id===id).username;offset=0;return act('go','permissions')}
 if(a==='signature'||a==='stopSignature'){
  const r=mailboxes.rows.find(x=>x.employee.id===id),path='admin/mailboxes/'+id+'/signature';
  const change={email:r.address,mailboxId:r.accountId};
  const save=async payload=>{
   try{await api(path,'PUT',{...change,...payload});}
   catch(e){throw Error(e.message.startsWith('sig')?mailboxText(e.message):e.message)}
  };
  if(a==='stopSignature')return modal(ui('停止签名同步','Stop signature sync'),'<p>'+esc(r.address)+'</p>'+
   ui('<p>删除本地授权资料，保留邮件端现有签名。</p>','<p>Delete local authorization and data. Keep the current mail signature.</p>'),
   ui('停止同步','Stop sync'),()=>save({approved:false}));
  let source;
  try{source=await api(path)}catch(e){throw Error(e.message.startsWith('sig')?mailboxText(e.message):e.message)}
  const keys=['name','department','title','phone'],labels=ui('姓名|部门|职务|可公开的办公电话','Name|Department|Job title|Public office phone').split('|');
  const description='<p>'+esc(r.employee.username)+' · '+esc(r.address)+' · ID '+esc(r.accountId)+'</p>'+
   ui('<p>四项整体替换，留空将清除该项。每项最多 256 个 UTF-8 字节。请勿填写私人号码。</p>','<p>All four fields are replaced. Blank clears a field. Limit 256 UTF-8 bytes per field. No private numbers.</p>');
  return modal(ui('企业签名资料','Corporate signature'),description+
   keys.map((key,i)=>field(key,labels[i],source.profile?.[key]??'','text','autocomplete="off"')).join('')+
   '<label><input type="checkbox" name="approved" required> '+ui('已核对邮箱归属、ID 和公开授权，确认覆盖四项资料','I verified ownership, ID and permission to publish all four fields')+'</label>',
   ui('授权并同步','Authorize and sync'),async d=>{
    if(!d.approved||keys.some(k=>typeof d[k]!=='string'||new TextEncoder().encode(d[k]).length>256||/[\x00-\x1f\x7f-\x9f]/.test(d[k])))throw Error(mailboxText('sigInvalid'));
    await save({approved:true,profile:Object.fromEntries(keys.map(k=>[k,d[k]]))});
    return mailboxText('sigQueued');
   });
 }
 if(a.startsWith('delegate-')){
  const action=a.slice(9),e=mailboxes.delegations.entries.find(x=>x.id===id),p=e.pending;
  return modal(delegationTitle(action),'<p>'+esc((p||e.grant)?.username||ui('当前账号','My account'))+' → admin@'+esc(mailboxes.domain)+'</p><p>'+
   (p?delegationTitle(p.action)+' · '+esc(p.operator)+'<br>':'')+esc(id)+'</p><p>'+
   ui('授予完整邮箱管理权限或撤销该授权，需另一名平台管理员在 24 小时内复核。独立本地登录保持不变。','Granting or revoking full mail administration requires a second administrator within 24 hours. Local login remains available.')+'</p>',
   ui('确认','Confirm'),async()=>{await api('admin/mail-delegations','POST',{action,target:id,request:p?.request||'00000000-0000-0000-0000-000000000000'});});
 }
 if(a==='mailDiagnose'){
  const check=await api('admin/mailboxes/diagnose','POST',{});
  return toast(check.ok?ui('邮箱 SSO 与管理 API 连接正常','Mail SSO and management API passed'):mailboxText(check.reason));
 }
 if(a==='scanMailSecurity'){await api('admin/mail-security/scan','POST',{});return load();}
 if(a==='mailSync'){
  await api('admin/mailboxes/sync','POST');return toast(ui('已请求同步，请稍后刷新','Sync requested. Refresh shortly.'));
 }
 if(a.startsWith('mb-')){
  const r=mailboxes.rows.find(x=>x.employee.id===id),action=a.slice(3);
  const title={verify:ui('按人事记录核验同名企业邮箱','Verify corporate email against HR records'),create:ui('开通邮箱','Provision mailbox'),bind:ui('确认邮箱归属并关联','Confirm ownership and link'),quota:ui('调整容量','Change quota'),freeze:ui('冻结邮箱登录','Freeze mailbox sign-in'),restore:ui('恢复邮箱登录','Restore mailbox sign-in')}[action];
  let html='<p>'+esc(r.employee.username)+' · '+esc(r.address)+'</p>';
  if(action==='quota')html+=field('quotaMiB',ui('新容量（MiB）','New quota (MiB)'),r.limit||5120,'number','required min="1" max="1048576" step="1"');
  if(action==='bind'&&r.bound)html+='<p>'+ui('请先在 Mailnora 核对已绑定的 subject 与此员工 ID 一致。','Check that the bound subject in Mailnora matches this employee ID.')+'<br><code>'+esc(id)+'</code></p>';
  if(action==='bind'||action==='verify')html+=field('confirm',ui('核实邮箱归属后输入完整主邮箱','Verify ownership and type the primary address'));
  if(action==='freeze')html+=ui('<p>保留邮件，限制新登录。已有会话可能继续有效。</p>','<p>Mail is retained. Existing sessions may remain active.</p>');
  return modal(title,html,ui('确认','Confirm'),async d=>{
   if((action==='bind'||action==='verify')&&d.confirm!==r.address)throw Error(ui('邮箱不匹配','Email mismatch'));
   try{await api('admin/mailboxes/'+id,'POST',{action,address:r.address,accountId:r.accountId,quotaMiB:Number(d.quotaMiB||0)})}
   catch(e){throw Error(mailboxText(e.message))}
   return ui('邮箱管理状态已更新','Mailbox management updated');
  });
 }
 if(a==='smtp'||a==='smtpTest'){
  const t=workspace.t,c=await api('admin/mail');
  if(a==='smtpTest'){
   if(!c.recipients)throw Error(t('请先保存邮件配置','Save email settings first'));
   return modal(t('发送测试邮件','Send test email'),'<p>'+esc(c.sender)+' → '+esc(c.recipients)+'</p>',t('确认发送','Send'),async()=>{
    await api('admin/mail/test','POST',{});return t('邮件服务器已接受测试邮件，请检查收件箱','SMTP accepted the message. Check your inbox.');
   });
  }
  return modal(t('管理员邮件通知','Admin email alerts'),
   select('enabled',t('自动发送','Delivery'),{on:t('开启','On'),off:t('关闭','Off')},c.enabled?'on':'off')+
   select('level',t('证书告警范围','Certificate alerts'),{all:t('警告及严重事件','Warning and critical'),critical:t('仅严重事件','Critical only')},c.criticalOnly?'critical':'all')+
   field('host',t('SMTP 服务器域名','SMTP host'),c.host)+
   select('port',t('端口与加密','Port and TLS'),{465:'465 · TLS',587:'587 · STARTTLS',25:'25 · STARTTLS'},String(c.port))+
   field('username',t('发信账号（免认证中继可留空）','SMTP user (optional for relay)'),c.username,'text','autocomplete="off"')+
   field('password',t('SMTP 密码','SMTP password')+(c.hasPassword?t('（留空保留）',' (blank keeps current)'):''),'','password','autocomplete="new-password"')+
   field('sender',t('发件邮箱','From'),c.sender,'email')+
   field('recipients',t('管理员邮箱（英文逗号分隔）','Recipients (comma-separated)'),c.recipients)+
   '<p>'+t('建议先关闭自动发送，保存后发送测试邮件，确认收到再开启。','Save with delivery off, send a test and enable after receipt.')+'</p>',
   t('保存','Save'),async d=>{
    await api('admin/mail','PUT',{enabled:d.enabled==='on',criticalOnly:d.level==='critical',host:d.host.trim(),port:Number(d.port),username:d.username.trim(),password:d.password,sender:d.sender.trim(),recipients:d.recipients.trim()});
    return t('邮件设置已保存','Email settings saved');
   });
 }
 if(a==='pairPC'&&workspace){
  const {code}=await api('workspace/pair','POST',{});
  modal(workspace.t('设备配对码','Device pairing code'),'<p>'+workspace.t('仅限本机安装窗口使用，10 分钟内有效，重新生成会使前一个码失效。不要发给他人。','Paste only into Setup on this PC. Valid for 10 minutes or until replaced. Never share this code.')+'</p><input readonly id="copyText" value="'+esc(code)+'">'+btn('copyOnboard',workspace.t('复制','Copy')));
  return;
 }
 if(a==='copyOnboard'){
  const field=$('#copyText');field.select();
  try{await navigator.clipboard.writeText(field.value);toast(workspace?.t('已复制','Copied')||ui('已复制','Copied'))}
  catch{toast(ui('请按 Ctrl+C 复制','Press Ctrl+C to copy'))}
  return;
 }
 if(a==='onboard'){
  const user=users.rows.find(x=>x.id===id&&x.enabled&&!x.onboardingComplete);
  if(!user)throw Error(ui('请刷新用户列表','Refresh the user list'));
  const p=(await api('admin/ca-lifecycle')).state?.onboarding;
  if(!p)throw Error(ui('通用安装包未就绪，请检查 CA 签名公钥、工作台地址和 CA 告警','Installer unavailable. Check the signing key, workspace URL and CA alerts.'));
  const t=workspace?.t||((zh,en)=>zh);
  const notice=employeeNotice(user,p);
  const preview='<p>'+t('以下说明不含密码。请通过可信渠道私发给本人。','These instructions omit the password. Send privately.')+'</p>'+
   '<textarea readonly id="copyText" class="notice-text" rows="12">'+esc(notice)+'</textarea><div class="notice-tools">'+
   btn('copyOnboard',t('仅复制接入说明','Copy instructions only'),'','link')+'</div>';
  const title=t('入职通知 · ','Onboarding · ')+user.username;
  if(!user.canReissue)return modal(title,preview);
  modal(title,preview+'<label class="notice-confirm"><input type="checkbox" required name="confirm">'+
   t('初始密码遗失？我确认要生成新临时密码，旧密码将立即失效。','Lost the initial password? I confirm replacing it immediately.')+'</label>',
   t('重发临时密码并生成完整通知','Generate new password and notice'),async d=>{
    if(!d.confirm)throw Error(t('请确认更换密码','Confirm password replacement'));
    const result=await api('admin/users/'+id+'/reissue','POST',{username:user.username});
    if(!result?.temporaryPassword)throw Error(t('未收到临时密码，请刷新重试','No password returned. Refresh and retry.'));
    return welcomeDialog(user,p,result,t('已生成新临时密码 · ','New temporary password · '));
   });
  return;
 }
 if(a==='employeeSetup')return saveFile(await api('workspace/installer','POST',{}),'TrustForge-Setup.exe');
 if(a==='accept'||a==='reject'){
  const app=lifecycle.waiting.find(d=>d.id===id);
  return modal(a==='accept'?ui('批准办公电脑','Approve computer'):ui('拒绝接入','Reject enrollment'),'<p>'+esc(app.user)+' · '+esc(app.name)+ui('</p><p>请核对电脑显示的设备编号 ','</p><p>Verify the ID displayed on the computer: ')+esc(id.slice(0,12))+ui('。批准后设备纳入 CA 分发范围。</p>','. Approval enables CA distribution to this device.</p>'),ui('确认','Confirm'),async()=>{
   await api('admin/ca-lifecycle','POST',{action:a,value:id});return ui('已处理','Done');
  });
 }
 if(a==='withdrawPolicy')return modal(ui('撤回分流策略','Withdraw DNS policy'),ui('<p>所有已启用集中管理的办公电脑下次联网时将移除本平台管理的分流规则。</p>','<p>Centrally managed computers will remove TrustForge DNS rules the next time they connect.</p>'),ui('撤回','Withdraw'),async()=>{
  await api('admin/ca-lifecycle','POST',{action:'withdraw',value:''});return ui('撤回已发布','Withdrawal published');
 });
 if(a==='publishPolicy'){
  const p=lifecycle.policy||{};
  const vendors=[['OpenVPN','interface','cidr'],[ui('深信服 SSL VPN','Sangfor SSL VPN'),'sangforInterface','sangforCIDR'],[ui('华为 VPN','Huawei VPN'),'huaweiInterface','huaweiCIDR']];
  return modal(ui('统一下发 VPN 策略','Publish VPN policy'),
   select('mode',ui('DNS 管理模式','DNS management mode'),policyModes,policyMode(p))+
   ui('<p>自动识别优先使用能正确解析工作台的系统 DNS。VPN 原生接管只监测。TrustForge 接管先验证隧道 DNS，遇到已有冲突规则时暂停。</p>','<p>Automatic mode uses system DNS when it resolves the workspace correctly. Native VPN mode only monitors. Managed mode verifies tunnel DNS and pauses on conflicting rules.</p>')+
   field('domain',ui('企业域名','Company domain'),p.domain||location.hostname.split('.').slice(1).join('.'))+
   field('portalIP',ui('工作台 IPv4','Workspace IPv4'),p.portalIP)+field('primary',ui('主 DNS','Primary DNS'),p.primary)+field('secondary',ui('备用 DNS（可选）','Secondary DNS (optional)'),p.secondary,'text','')+
   ui('<p>网卡和地址池均可填 auto。指定网卡全名时请填写实际 CIDR。两项同时留空可停用该厂商。</p>','<p>Both fields accept auto. When specifying an adapter name, enter its actual CIDR. Leave both blank to disable a vendor.</p>')+
   vendors.map(([name,i,c])=>'<fieldset><legend>'+name+'</legend>'+field(i,ui('网卡','Adapter'),p[i]??'auto','text','maxlength="128"')+field(c,ui('地址池','Address pool'),p[c]??'auto','text','maxlength="18"')+'</fieldset>').join('')+
   ui('<p>仅用于已启用集中管理的终端。请先升级客户端至 v0.3.3，旧版收到新模式会撤回分流。</p>','<p>For centrally managed endpoints only. Upgrade clients to v0.3.3 first. Older versions withdraw split DNS on receiving the new mode.</p>'),ui('发布策略','Publish policy'),async d=>{
    for(const [,i,c] of vendors){d[i]=d[i].trim();d[c]=d[c].trim()}
    const result=await api('admin/ca-lifecycle','POST',{action:'policy',value:JSON.stringify(d)});
    return ui('已发布策略 v','Published policy v')+result.revision;
   });
 }
 if(a==='diagnoseEndpoint'){
  await api('admin/ca-lifecycle','POST',{action:'diagnose',value:id});return load();
 }
 if(a==='networkPolicy'){
  const profiles=[['OpenVPN','interface','cidr','openvpnNative'],[ui('深信服 SSL VPN','Sangfor SSL VPN'),'sangforInterface','sangforCIDR','sangforNative'],[ui('华为防火墙 VPN','Huawei firewall VPN'),'huaweiInterface','huaweiCIDR','huaweiNative']];
  return modal(ui('导出 VPN 分流策略','Export VPN split DNS policy'),
   field('domain',ui('企业域名后缀','Company domain suffix'),location.hostname.split('.').slice(1).join('.'))+
   field('portalIP',ui('当前工作台域名的预期 IPv4','Expected workspace IPv4'))+field('primary',ui('主 DNS IPv4','Primary DNS IPv4'))+field('secondary',ui('备用 DNS IPv4（可选）','Secondary DNS IPv4 (optional)'),'','text','')+
   profiles.map(([name,i,c,n])=>'<fieldset><legend>'+name+'</legend>'+field(i,ui('网卡全名','Full adapter name'),'','text','')+field(c,ui('VPN 地址池（CIDR）','VPN pool (CIDR)'),'','text','')+select(n,ui('DNS 管理','DNS management'),{native:ui('仅诊断，保留网关配置','Diagnostics only, keep gateway settings'),split:ui('启用企业分流','Enable split DNS')},'native')+'</fieldset>').join('')+
   ui('<p>至少填写一组网卡与地址池。多条隧道同时匹配时暂停接管。请由终端管理员核对后安装 network.json。</p>','<p>Enter at least one adapter and pool. Management pauses if multiple tunnels match. Have an endpoint administrator verify and install network.json.</p>'),ui('下载策略','Download policy'),async d=>{
    const ip=s=>s.split('.').length===4&&s.split('.').every(x=>String(Number(x))===x&&/^\d+$/.test(x)&&Number(x)<256);
    let count=0;
    for(const [name,i,c,n] of profiles){
     d[i]=d[i].trim();d[c]=d[c].trim();
     if(!d[i]&&!d[c]){delete d[n];continue}
     const [addr,bits,...rest]=d[c].split('/');
     if(!d[i]||!ip(addr)||!bits||rest.length||!/^\d+$/.test(bits)||+bits<8||+bits>32||addr.split('.').reduce((v,x)=>v*256+Number(x),0)%2**(32-Number(bits)))throw Error(name+ui(' 请填写完整网卡名和规范网段',' Enter the full adapter name and a valid network'));
     d[n]=d[n]==='native';count++;
    }
    if(!count||![d.portalIP,d.primary].every(ip)||(d.secondary&&!ip(d.secondary))||d.primary===d.secondary||!d.domain.includes('.')||!location.hostname.endsWith('.'+d.domain))throw Error(ui('请核对 VPN、域名与 DNS 地址','Check the VPN, domain and DNS addresses'));
    saveFile(new Blob([JSON.stringify(d,null,2)],{type:'application/json'}),'network.json');
    return ui('已导出，请由终端管理员安装','Exported. Ask an endpoint administrator to install it.');
   });
 }
 if(a==='firstPin')return modal(ui('初始化离线签名公钥','Bind offline signing key'),
  '<p>'+ui('已有安全保管的签名密钥可直接使用原公钥。新建时在离线机空目录执行以下命令，只带回 signing.pem，严禁上传 signing.key。绑定后不能在此替换。','Reuse a trusted public key or run this in an empty offline folder. Transfer only signing.pem, never signing.key. Binding cannot be replaced here.')+'</p><code>python3 -I rotate.py offline-init</code>'+
  '<label>signing.pem<input type="file" name="pem" required accept=".pem"></label>'+
  field('fingerprint',ui('离线机显示的公钥 SHA-256','Public key SHA-256 from offline host'),'','text','required pattern="[0-9a-fA-F]{64}" autocomplete="off"')+
  '<p>'+ui('在主服务器执行，获取仅用于首次绑定的授权码。','On the primary server, read the one-time code.')+'</p><code>sudo cat /etc/trustforge/rotation/setup-code</code>'+
  field('code',ui('首次绑定授权码','One-time code'),'','password','required pattern="[0-9a-fA-F]{32}" autocomplete="off"'),ui('核对并绑定','Verify and bind'),pinSigningKey);
 if(a==='setupDownload'){
  const file=await api('admin/ca-client/TrustForge-Setup.exe');
  const hash=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',await file.arrayBuffer())),b=>b.toString(16).padStart(2,'0')).join('');
  if(hash!==lifecycle.state.onboarding?.sha256)throw Error(ui('文件已变更，请刷新。','File changed. Refresh first.'));
  return saveFile(file,'TrustForge-Setup.exe');
 }
 if(a==='caDownload')return saveFile(await api('admin/ca-client/'+id),id);
 if(a==='retireCA')return modal(ui('注销信任设备','Decommission trusted device'),ui('<p>确认设备 ','<p>Confirm device ')+esc(lifecycle.devices.find(d=>d.id===id).name)+ui(' 已退役。第二名管理员确认后凭据作废，终端上的证书将保留。</p>',' is retired. Credentials are invalidated after a second administrator confirms. Installed certificates remain.</p>'),ui('确认注销','Confirm decommissioning'),async()=>{
  const r=await api('admin/ca-lifecycle','POST',{action:'retire',value:id});
  return r.queued?ui('设备已注销','Device decommissioned'):ui('等待另一名管理员通过同一设备的注销按钮复核','A second administrator must confirm using the same device action');
 });
 if(a==='rotation'){
  if(id==='enroll')return modal(ui('登记设备','Register device'),field('name',ui('唯一设备名','Unique device name'))+ui('<p>将下载含专属凭据的 config.json。请安全传输，只用于该设备。</p>','<p>The downloaded config.json contains private credentials. Transfer it securely and use only on this device.</p>'),ui('登记并下载','Register and download'),async d=>{
   const {token,pin,minimum}=await api('admin/ca-lifecycle','POST',{action:'enroll',value:d.name.trim()});
   saveFile(new Blob([JSON.stringify({portal:location.origin,token,pin,minimum})],{type:'application/json'}),'config.json');
   return ui('已登记，请核对离线公钥并安装客户端','Registered. Verify the offline public key and install the client.');
  });
  const request=id==='request',activate=id.startsWith('activate-');
  return modal(request?ui('生成离线签名请求','Generate offline signing request'):activate?ui('审批切换签发链','Approve issuer switch'):ui('审批分发根证书','Approve root distribution'),
   request?ui('<p>只生成中间密钥和请求，不会改变当前信任链。</p>','<p>Generate only an intermediate key and request. The active chain stays unchanged.</p>'):
    ui('<p>请与离线签名机逐项比对。第二人确认后自动执行。','<p>Compare all values with the offline signer. The second approval starts execution.')+(activate?ui('请先确认未纳管设备也已更新，切换期间签发会短暂中断。','Confirm unmanaged devices are updated. Issuance briefly pauses during the switch.'):ui('设备将把新根加入系统信任库。','Devices will add the new root to their system trust store.'))+ui('</p><p>根 SHA-256</p><code class="wrap">','</p><p>Root SHA-256</p><code class="wrap">')+esc(lifecycle.state.candidate)+ui('</code><p>签名包 SHA-256</p><code class="wrap">','</code><p>Signed package SHA-256</p><code class="wrap">')+esc(lifecycle.state.digest)+'</code>',
   ui('确认','Confirm'),async()=>{
    const result=await api('admin/ca-lifecycle','POST',{action:request?'request':'approve',value:id});
    return result.queued?ui('已排队，请在巡检后刷新','Queued. Refresh after the next check.'):ui('已记录，请另一名平台管理员复核','Recorded. Ask another platform administrator to review.');
   });
 }
 if(workspace&&(a==='password'||a==='authorize'))return workspace.authorize(a==='password');
 if(workspace&&page==='audit'&&a==='exportAudit')return saveFile(new Blob([JSON.stringify(activity,null,2)],{type:'application/json'}),'trustforge-audit.json');
 if(a==='dr'){
  const warning=['backup','nas','daily'].includes(id)?ui('<p>执行备份时 DNS、管理后台、身份服务和 CA 将短暂停机。请先确认辅助 DNS 和维护窗口。</p>','<p>Backups briefly stop DNS, the console, identity provider and CA. Confirm secondary DNS and the maintenance window first.</p>'):
   id==='sync'?ui('<p>将允许已绑定的辅助机通过指定 TSIG 传送主区，并启用变更通知。</p>','<p>Allow the linked secondary to transfer the primary zone using the specified TSIG and enable change notifications.</p>'):ui('<p>操作由服务器异步执行，请稍后刷新查看结果。</p>','<p>The server will run this task in the background. Refresh later for results.</p>');
  const hours=Object.fromEntries(Array.from({length:24},(_,i)=>[String(i).padStart(2,'0'),i+':00']));
  return modal(drLabels[id],warning+(id==='daily'?select('hour',ui('服务器本地时间','Server local time'),hours,'02'):''),ui('确认提交','Submit'),async d=>{
   await api('admin/recovery/'+(id==='daily'?'daily-'+d.hour:id),'POST');
   return ui('已提交，请稍后刷新检查执行结果','Submitted. Refresh later for results.');
  });
 }
 const s=services.find(v=>v.id===id),c=certs.find(v=>v.serviceId===id),u=users.rows?.find(v=>v.id===id);
 const path='services/'+id;
 if(a==='batchArchive'){
  const candidates=currentServices().filter(s=>['missing','mismatch','ok'].includes(resource(s.id)?.status)&&!resource(s.id).busy);
  if(!candidates.length)return toast(ui('没有可归档的独立服务','No standalone services available for archiving'));
  return modal(ui('批量归档','Archive in bulk'),candidates.map(s=>'<label><input type="checkbox" name="'+esc(s.id)+'">'+nameOf(s)+'</label>').join('')+
   ui('<p>将逐项停止签发与自动续期，保留 DNS 和证书。失败项可在刷新后重试。</p>','<p>Issuance and renewal will stop for each service. DNS and certificates remain. Refresh to retry failures.</p>')+field('confirm',ui('输入 ARCHIVE 确认','Enter ARCHIVE to confirm')),ui('归档所选服务','Archive selected services'),async d=>{
    const selected=candidates.filter(s=>d[s.id]);
    if(!selected.length||d.confirm!=='ARCHIVE')throw Error(ui('请选择服务并输入 ARCHIVE','Select services and enter ARCHIVE'));
    const failed=[];
    for(const s of selected){
     try{await api('admin/services/lifecycle','POST',{id:s.id,confirm:s.name,updatedAt:s.updatedAt,action:'archive',expected:resource(s.id).value});health.delete(s.id)}
     catch{failed.push(s.name)}
    }
    return ui('已归档 ','Archived ')+(selected.length-failed.length)+ui(' 项',' items')+(failed.length?ui('，未完成：','. Incomplete: ')+failed.join('、'):'');
   });
 }
 if(a==='primaryMove'){
  const hosts=resourceScan.platform;
  if(!model.dnsServers.length||!hosts.length)throw Error(ui('尚未识别到本机内网地址或主区域','Local IP or primary zone unavailable'));
  return modal(ui('迁移平台 IP','Migrate platform IP'),table(ui('核心 A 记录','Core A records'),ui('域名|当前解析','Domain|Current DNS'),hosts.map(h=>row(esc(h.name),esc(h.addresses.join(', ')||ui('缺失','Missing')))))+
   select('address',ui('已绑定的本机新地址','New IP already assigned to this host'),Object.fromEntries(model.dnsServers.map(v=>[v,v])),model.dnsServers[0])+
   field('confirm',ui('输入原 IPv4 确认迁移','Enter the previous IPv4 to confirm'))+ui('<p>同时同步终端策略中引用的原 IP。请先保留新旧地址，核对管理网段。操作不改网卡、VPN 网关或外部 DNS。切换后重新验证登录。</p>','<p>Endpoint policies referencing the old address will also change. Keep both addresses and verify management networks first. Adapters, VPN gateways and external DNS stay unchanged. Verify login after migration.</p>'),
   ui('迁移核心解析','Migrate core records'),async d=>(await api('admin/services/lifecycle','POST',{...d,action:'primary'})).message);
 }
 if(a.startsWith('life-'))return lifecycleDialog(a.slice(5),s,resource(id));
 if(a==='newZone')return modal(ui('新增域名区域','Add DNS zone'),
  field('zone',ui('内网主域名','Internal domain'),'','text',ui('required maxlength="253" placeholder="例如 corp.internal"','required maxlength="253" placeholder="Example: corp.internal"'))+
  ui('<p>创建独立的主区域，授权平台管理记录及证书验证。已有区域只尝试接入，不覆盖原权限。请确认该域名由你管理，避免遮蔽现有解析。</p>','<p>Create a primary zone and authorize record management and certificate validation. Existing permissions are preserved. Confirm domain ownership to avoid masking existing records.</p>')+
  ui('<p>不会更改当前后台和登录地址。创建后请继续添加 A 记录。</p>','<p>Console and login addresses stay unchanged. Add A records after creation.</p>'),ui('创建并接入','Create and connect'),async d=>{
   const added=await api('admin/dns/zones','POST',{zone:d.zone.trim()});
   zone=added.zone;return (added.existing?ui('已接入 ','Connected '):ui('已创建 ','Created '))+zone;
  });
 if(a==='inspect')return inspectAll(id);
 if(a==='report')return modal(ui('检查详情 · ','Check details · ')+s.name,reportHtml(health.get(id)));
 if(a==='repair'){
  const r=health.get(id),plan=r.repair;
  return modal(ui('修复确认 · ','Confirm repair · ')+s.name,nameOf(s)+
   (plan.policy?ui('<p>启用自动续期，并将提前时间设为 30 天，覆盖原有提前量。</p>','<p>Enable automatic renewal and replace the current lead time with 30 days.</p>'):'')+
   (plan.issue?ui('<p>申请新证书并部署到该服务，将重载目标服务。任务结束后请重新检查各端口。</p>','<p>Request and deploy a certificate and reload the service. Check all ports after completion.</p>'):'')+
   ui('<p>不会修改 DNS、网络或告警接收端。</p>','<p>DNS, networking and alert destinations stay unchanged.</p>'),ui('确认修复','Confirm repair'),async()=>{
    const result=await api(path+'/health/repair','POST',plan);
    health.delete(id);
    if(result.jobId){page='jobs';return ui('已提交修复任务 ','Repair job submitted: ')+result.jobId}
    await inspectAll(id);return ui('策略已更新，已重新检查','Policy updated and checked');
   });
 }
 if(a==='fold'){
  const button=$('#sidebar .group-toggle[data-id="'+id+'"]');
  const fold=button.getAttribute('aria-expanded')==='true';
  button.setAttribute('aria-expanded',String(!fold));
  if(fold)expandedGroups.delete(id);else expandedGroups.add(id);
  return;
 }
 if(a==='closePage'){
  const index=openPages.indexOf(id);
  if(index<1)return;
  openPages.splice(index,1);
  if(page!==id)return nav();
  return act('go',openPages[index]||openPages[index-1]);
 }
 if(a==='toggleRetired'){showRetiredCertificates=!showRetiredCertificates;return render()}
 if(a==='go'){page=id;if($('aside').classList.contains('open'))$('#menu').click();window.scrollTo(0,0);return load()}
 if(a==='offlineEnroll')return offlineEnroll();
 if(a==='create')return serviceForm();
 if(a==='httpsCheck')return verifyForm(id);
 if(a==='enroll'||a==='dnsSetup')return enrollForm(a==='dnsSetup');
 if(a==='connect'){
  toast(ui('正在连接目标服务器…','Connecting to target…'));const r=await api(path+'/connection-test','POST');
  return toast(r.success?ui('SSH 和部署配置检查通过','SSH and deployment settings verified'):r.error||ui('连接失败','Connection failed'));
 }
 if(a==='settings'||a==='edit'){
  const edit=a==='edit';
  const details=edit?'<p>'+esc(s.host)+':'+esc(s.port)+' · '+esc(s.sans.join(' · '))+'</p>'+
   field('name',ui('服务名称','Service name'),s.name,'text','required maxlength="128"')+
   '<div class="grid">'+field('owner',ui('负责人','Owner'),s.owner,'text','required maxlength="256"')+
   field('environment',ui('所属环境','Environment'),s.environment,'text','required maxlength="64"')+'</div>':nameOf(s);
  return modal(edit?ui('编辑服务','Edit service'):ui('调整续期策略','Edit renewal policy'),details+select('enabled',ui('服务','Service'),{yes:ui('启用','Enable'),no:ui('停用','Disable')},s.enabled?'yes':'no')+
  select('renew',ui('自动续期','Renewal'),{yes:ui('开启','On'),no:ui('关闭','Off')},s.renewalEnabled?'yes':'no')+field('lead',ui('到期前多久开始续期（分钟）','Renewal lead time (minutes)'),minutes(s),'number','required min="1" max="525600"')+ui('<p>提前时间应小于证书寿命。停用服务将阻止新申请和自动续期，已运行的任务不会中止。</p>','<p>Lead time must be shorter than certificate lifetime. Disabling a service blocks new requests and renewals. Running jobs continue.</p>'),ui('保存','Save'),async d=>{
   const changes={enabled:d.enabled==='yes',renewalEnabled:d.renew==='yes',leadMinutes:+d.lead,updatedAt:s.updatedAt};
   if(edit){
    for(const k of ['name','owner','environment']){
     if(!d[k].trim())throw Error(ui('服务名称、负责人和所属环境不能为空','Service name, owner and environment are required'));
     changes[k]=d[k].trim();
    }
   }
   await api(path+'/settings','PUT',changes);
   health.delete(id);
   return edit?ui('服务已更新','Service updated'):ui('续期策略已更新','Renewal policy updated');
  });
 }
 if(a==='config'){
  const file=id.replaceAll('-','')+'.json';
  const json=JSON.stringify(s,['certificatePath','chainPath','privateKeyPath','fileOwner','fileGroup','fileMode','remoteHelperId','reloadActionId','healthCheckId'],2);
  return modal(ui('部署配置','Deployment settings'),nameOf(s)+ui('<p>在目标服务器上将文件保存为以下路径，由 root 持有，权限 0600。</p><pre>/etc/trustforge/services/','<p>Save the file at this path on the target server with root ownership and mode 0600.</p><pre>/etc/trustforge/services/')+file+'</pre><pre>'+esc(json)+'</pre>',ui('下载配置','Download settings'),()=>{
   saveFile(new Blob([json]),file);return ui('已生成部署配置','Deployment settings generated');
  });
 }
 if(a==='issue'){
  const list=services.filter(x=>x.enabled);if(!list.length)return toast(ui('请先登记并启用服务','Register and enable a service first'));
  const key=crypto.randomUUID();
  return modal(ui('申请并部署证书','Request and deploy certificate'),select('service',ui('目标服务','Target service'),Object.fromEntries(list.map(x=>[x.id,x.name+' · '+x.sans.join(', ')])),id)+
   ui('<p>申请通过后将替换目标服务当前使用的证书并执行重载。私钥在目标服务器生成并保留。</p>','<p>Approval replaces the active certificate and reloads the service. The private key is generated and retained on the target server.</p>'),ui('确认申请','Confirm request'),async d=>{
    await api('services/'+d.service+'/certificate-jobs','POST',null,key);page='jobs';return ui('签发任务已提交','Issuance job submitted');
   });
 }
 if(a==='details')return modal(ui('当前证书','Current certificate'),nameOf(s)+ui('<pre>部署时间　','<pre>Deployed  ')+date(c.activatedAt)+ui('\n到期时间　','\nExpires  ')+date(c.certificateNotAfter)+'\nSHA-256\n'+esc(c.fingerprint)+'</pre>'+tag(...certStatus(c)));
 if(a==='download')return modal(ui('下载公开证书','Download public certificate'),select('type',ui('PEM 文件','PEM file'),{leaf:ui('仅服务器证书','Server certificate only'),fullchain:ui('完整证书链','Full certificate chain')})+ui('<p>下载内容不包含私钥。</p>','<p>The private key is excluded.</p>'),ui('下载','Download'),async d=>{
  saveFile(await api('certificate-jobs/'+id+'/pem?chain='+(d.type==='fullchain')),id+'-'+d.type+'.pem');return ui('下载已开始','Download started');
 });
 if(a==='revoke'){
  const key=crypto.randomUUID();
  return modal(ui('吊销当前证书','Revoke current certificate'),nameOf(s)+'<pre>'+esc(c.fingerprint)+ui('</pre><p class="danger">吊销不可撤销，可能导致 HTTPS 访问中断。自动续期设置将保留。</p>','</pre><p class="danger">Revocation is permanent and may interrupt HTTPS access. Renewal settings will be retained.</p>')+
   select('reason',ui('吊销原因','Reason for revocation'),{KeyCompromise:ui('私钥泄露','Key compromised'),Superseded:ui('已被替换','Superseded'),CessationOfOperation:ui('停止使用','Service discontinued'),AffiliationChanged:ui('归属变更','Affiliation changed'),Unspecified:ui('其他','Other')},'Unspecified')+field('confirm',ui('请输入服务名称确认','Enter the service name to confirm')),ui('确认吊销','Confirm revocation'),async d=>{
    if(d.confirm!==s.name)throw Error(ui('服务名称不匹配','Service name does not match'));
    const r=await api(path+'/revocations','POST',{reason:d.reason,expectedJobId:c.jobId},key);
    return r.revocation.state==='Revoked'?ui('证书已吊销','Certificate revoked'):ui('吊销处理中，请稍后刷新','Revocation pending. Refresh later.');
   });
 }
 if(['add','update','delete'].includes(a)){
  const add=a==='add',del=a==='delete',r=add?{}:records[+id];
  const linked=del&&['A','AAAA','CNAME'].includes(r.type)?currentServices().filter(t=>t.sans.some(n=>n.toLowerCase().replace(/\.$/,'')===r.name.toLowerCase().replace(/\.$/,''))):[];
  if(admin&&linked.length===1&&r.type==='A'){
   const scan=await api('admin/services/lifecycle');
   const item=scan.rows.find(x=>x.id===linked[0].id);
   if(item?.status==='ok'&&item.value===r.value&&item.zone===zone)return lifecycleDialog('detach',linked[0],item);
  }
  const host=add?'':r.name===zone?'@':r.name.slice(0,-zone.length-1);
  const mxFields='<div id="mxFields">'+field('preference',ui('MX 优先级（数值越小越优先）','MX preference (lower is preferred)'),r.preference??10,'number','required min="0" max="65535" step="1"')+
   '<p>'+ui('为整个域收信时，主机记录填 @。记录值只填邮件服务器完整域名，例如 mail.','For domain-wide mail use @ as the host. Enter only the mail server hostname, for example mail.')+esc(zone)+
   ui('。请先为邮件服务器设置 A 或 AAAA 记录。','. Configure an A or AAAA record for the mail server first.')+'</p></div>';
  modal(({add:ui('新增','Add'),update:ui('编辑','Edit'),delete:ui('删除','Delete')})[a]+ui(' DNS 记录',' DNS record'),ui('<p>区域　','<p>Zone  ')+esc(zone)+'</p>'+
   (add?field('host',ui('主机记录（根域名填 @）','Host (use @ for zone apex)'))+select('type',ui('类型','Type'),{A:'A',AAAA:'AAAA',CNAME:'CNAME',MX:'MX',TXT:'TXT'}):'<h3>'+esc(r.name)+' · '+esc(r.type)+'</h3>')+
   (del?'<pre>'+dnsValue(r)+ui('</pre><p class="danger">删除后该记录将不再提供解析。</p>','</pre><p class="danger">This record will no longer resolve after deletion.</p>')+(linked.length?ui('<p>仅删除解析，以下服务仍会保留原续期策略。多记录、共享或地址不符时请人工核对。</p>','<p>Only DNS will be deleted. The services below keep their renewal policies. Check shared names, multiple records and address mismatches manually.</p>')+linked.map(nameOf).join(''):'' ):(add||r.type==='MX'?mxFields:'')+field('value',ui('记录值','Value'),r.value)+field('ttl',ui('TTL（秒）','TTL (seconds)'),r.ttl??300,'number','required min="1"')),
   del?ui('确认删除','Confirm deletion'):ui('保存','Save'),async d=>{
    const h=(d.host||host).trim().toLowerCase().replace(/\.$/,'');
    if(add&&(h===zone||h.endsWith('.'+zone)))throw Error(ui('请只填写主机名，如 nas；根域名请填 @','Enter a host name such as nas, or @ for the zone apex'));
    const type=d.type||r.type;
    const mx=type==='MX'?{preference:del?r.preference:Number(d.preference),previousPreference:r.preference}:{};
    await api('admin/dns','POST',{zone,name:add?(h==='@'?zone:h+'.'+zone):r.name,type,value:d.value??r.value,previous:r.value,ttl:+(d.ttl||r.ttl),action:a,...mx});return ui('DNS 记录已更新','DNS record updated');
   });
  if(add){
   const {type,preference,value}=$('#edit').elements;
   type.onchange=()=>{
    const mx=type.value==='MX';
    $('#mxFields').hidden=preference.disabled=!mx;
    value.placeholder=mx?'mail.'+zone:'';
   };
   type.onchange();
  }
  return;
 }
 if(a==='next'||a==='prev'){offset+=a==='next'?20:-20;return load()}
 if(a==='team')return modal(ui('新增用户组','Add group'),field('name',ui('组名（文字、数字、短横线、下划线）','Group name (letters, digits, hyphens and underscores)'),'','text','required maxlength="48"'),ui('创建','Create'),async d=>{
  await api('admin/groups','POST',d);return ui('用户组已创建，尚未授权','Group created without access');
 });
 if(a==='repairMailbox'){
  if(!u||u.mailProtection||!u.enabled||u.id===model.subject)return;
  return modal(ui('确认邮箱授权','Confirm mailbox access'),'<p>'+esc(u.username)+'</p><p>'+ui('确认该员工有权使用企业邮箱。将加入 Mailnora 专用组并校验登录权限。不会解除冻结或认领同名邮箱。','Confirm this employee is entitled to email. Join the Mailnora group and verify access. This will not unfreeze or claim existing mailboxes.')+'</p>',ui('确认授权','Confirm'),async()=>{
   await api('admin/users/'+u.id+'/mail-access','POST',{username:u.username});
   return ui('已核对邮箱授权，请员工刷新权限。','Email access verified. Ask the employee to refresh access.');
  });
 }
 if(a==='renameUser'||a==='deleteUser'){
  if(!u||u.id===model.subject)throw Error(ui('请另一名平台管理员操作','Ask another platform administrator to proceed'));
  const label='<strong>'+esc(u.username)+'</strong>';
  if(a==='renameUser')return modal(ui('修改登录名','Change username'),label+field('newUsername',ui('新登录名','New username'),'','text','required minlength="3" maxlength="64" autocomplete="off"')+
   ui('<p>请使用小写英文、数字、点、下划线或短横线，以字母或数字开头。保留原账号、密码、邮箱和权限。请通知本人重新登录，并核对按用户名关联的业务应用。</p>','<p>Use lowercase letters, digits, dots, underscores or hyphens. Start with a letter or digit. The account, password, email and access are preserved. Ask the user to sign in again and check linked apps.</p>'),ui('确认改名','Confirm rename'),async d=>{
    const newUsername=d.newUsername.trim().toLowerCase();
    if(newUsername===u.username)throw Error(ui('请填写新的登录名','Enter a different username'));
    await api('admin/users/'+id+'/username','PUT',{username:u.username,newUsername});
    query='';offset=0;return ui('登录名已更新为 ','Username changed to ')+newUsername;
   });
  if(u.enabled)throw Error(ui('请先停用账号','Disable the account first'));
  return modal(ui('永久删除已停用账号','Permanently delete disabled account'),label+ui('<p>请先交接文件和邮箱，移除用户组、平台角色及设备绑定。删除后无法恢复原身份，同名重建会产生新 ID。此操作不删除业务应用数据。</p>','<p>Transfer files and email, then remove groups, platform roles and device bindings. Deletion is permanent. Recreating the username generates a new ID. Application data remains.</p>')+
   field('confirm',ui('输入完整用户名确认删除','Enter the full username to confirm deletion'),'','text','required autocomplete="off"'),ui('永久删除','Delete permanently'),async d=>{
    if(d.confirm!==u.username)throw Error(ui('用户名不匹配','Username does not match'));
    await api('admin/users/'+id+'?username='+encodeURIComponent(u.username),'DELETE');
    return ui('已删除账号','Account deleted');
   });
 }
 if(a==='member'){
  const choices=Object.fromEntries(users.teams.map(t=>[t.id,(u.groups.includes(t.id)?ui('移出','Remove'):ui('加入','Join'))+' · '+teamName(t)+'（'+(t.apps.map(k=>applications[k]).join('、')||ui('暂无应用','No applications'))+'）']));
  return modal(ui('调整用户组 · ','Edit groups · ')+u.username,select('groupId',ui('组成员操作','Membership action'),choices,'')+ui('<p>移出时会注销该用户的 Keycloak 会话。</p>','<p>Removing membership signs the user out of Keycloak.</p>'),ui('确认','Confirm'),async d=>{
   await api('admin/users/'+id+'/membership','PUT',{groupId:d.groupId,grant:!u.groups.includes(d.groupId)});return ui('用户组已更新','Group membership updated');
  });
 }
 if(a==='removeTeam'){
  const team=users.teams.find(t=>t.id===id);
  if(!team||team.reserved)throw Error(ui('系统组不可移除','System groups cannot be removed'));
  if(team.apps.length)throw Error(ui('请先通过「调整授权」撤销该组的应用授权','Revoke application access under Edit access first'));
  return modal(ui('移除用户组','Remove group'),ui('<p>将永久移除空组 <strong>','<p>Permanently remove the empty group <strong>')+esc(team.name)+ui('</strong>。此操作不可撤销。</p>','</strong>. This cannot be undone.</p>'),ui('确认移除','Confirm removal'),async()=>{
   await api('admin/groups/'+id+'?name='+encodeURIComponent(team.name),'DELETE');
   return ui('用户组已移除','Group removed');
  });
 }
 if(a==='appgrant'){
  const t=users.teams.find(t=>t.id===id);
  const choices=Object.fromEntries(Object.entries(applications).map(([k,v])=>[k,(t.apps.includes(k)?ui('撤销','Revoke'):ui('允许','Allow'))+' · '+v]));
  return modal(ui('应用授权 · ','Application access · ')+teamName(t),select('app',ui('应用登录权限','Application sign-in access'),choices,'')+ui('<p>变更影响组内所有成员。授权邮箱前请核对成员与邮箱归属。撤销后请检查其他组和已有会话。</p>','<p>Changes affect all group members. Verify mailbox ownership before granting access. After revocation, check other groups and existing sessions.</p>'),ui('确认','Confirm'),async d=>{
   await api('admin/groups/'+id+'/access','PUT',{app:d.app,grant:!t.apps.includes(d.app)});return ui('组授权已更新','Group access updated');
  });
 }
 if(a==='newuser')return modal(ui('新增 Keycloak 用户','Add Keycloak user'),field('username',ui('用户名','Username'))+field('email',ui('内网邮箱','Internal email'),'','email')+
  (users?.mailConfigured?'<label><input type="checkbox" name="enableMailbox" checked> '+ui('企业邮箱 · 允许登录个人邮箱（不授予管理权限）','Email · Personal inbox access only')+'</label>':'')+
  '<label><input type="checkbox" name="verifyCorporateEmail" value="on"> '+ui('已按人事记录核实同名企业邮箱归属（需接入 Mailnora，仅限新地址）','HR-verified matching corporate email (requires Mailnora, unused addresses only)')+'</label>'+ui('<p>创建成功后可一次复制入职通知与临时密码。员工首次登录必须修改密码。</p>','<p>Copy the onboarding message and temporary password together after creation. Users must change their password on first sign-in.</p>')+select('role',ui('平台角色','Platform role'),{none:ui('不授予平台权限','No platform access')},'none'),ui('创建','Create'),async d=>{
  const t=workspace?.t||((zh,en)=>zh);
  const p=(await api('admin/ca-lifecycle').catch(()=>null))?.state?.onboarding;
  d.enableMailbox=d.enableMailbox==='on';
  d.verifyCorporateEmail=d.verifyCorporateEmail==='on';
  const result=await api('admin/users','POST',d);offset=0;query='';
  if(!result?.temporaryPassword)throw Error(ui('未收到临时密码，请核对账号和服务端版本','Temporary password missing. Check the account and server version.'));
  return welcomeDialog({username:d.username.trim()},p,result,t('已创建 · ','Created · '));
 });
 if(a==='toggle'){
  return modal(u.enabled?ui('停用用户','Disable user'):ui('启用用户','Enable user'),esc(u.username),ui('确认','Confirm'),async()=>{
   await api('admin/users/'+id,'PUT',{enabled:!u.enabled});return ui('账号权限已更新','Account permissions updated');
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
