'use strict';
// Loaded before the shared console. Only the API exchanges codes and holds refresh tokens.
window.TFWorkspace = (() => {
 const client='tf-portal', pendingKey='tf.portal.pending';
 let language=localStorage.getItem('tf.language') || (navigator.language.startsWith('zh')?'zh-CN':'en');
 let config;
 const t=(zh,en)=>language==='en'?en:zh;
 const endpoint=path=>config.issuer+'/protocol/openid-connect/'+path;
 const encode=bytes=>btoa(String.fromCharCode(...bytes)).replaceAll('+','-').replaceAll('/','_').replace(/=+$/,'');
 const random=()=>encode(crypto.getRandomValues(new Uint8Array(32)));
 function menu(grants){
  const has=role=>grants.includes(role);
  const links=['desk','profile'];
  if(has('PlatformAdmin')||has('CertificateOperator')||has('Auditor')){
   links.push('home','cert','ca','renew','server');
   if(has('PlatformAdmin'))links.push('dns','users','permissions','mailboxes','mailsecurity','cloud');
   else if(has('Auditor'))links.push('permissions');
   links.push('health','alerts','jobs','audit');
   if(has('PlatformAdmin'))links.push('endpoints','databases','recovery');
  }
  if(!has('PlatformAdmin')){
   if(has('DnsAdmin'))links.push('dns');
   if(has('MailboxAdmin'))links.push('mailboxes','mailsecurity');
   if(has('CloudAdmin'))links.push('cloud');
  }
  return links;
 }
 function apps(grants,zone){
  const result=[];
  if(grants.includes('tf-access-nextcloud'))
   result.push(['cloud',t('云盘与文档','Files & documents'),'Nextcloud','https://nextcloud.'+zone+'/']);
  if(grants.includes('tf-access-stalwart'))
   result.push(['mail',t('企业邮箱','Email'),'Mailnora','https://mail.'+zone+'/account/']);
  if(grants.includes('tf-access-technitium'))
   result.push(['dns',t('高级 DNS 控制台','Advanced DNS'),'Technitium','https://dns.'+zone+'/sso/login']);
  return result;
 }
 const names={desk:'Workspace',profile:'My account',home:'Operations',cert:'Certificates',ca:'Certificate authority',
  permissions:'Permissions',cloud:'Nextcloud access',
  renew:'Renewal',server:'Servers',dns:'DNS management',users:'Identity & access',mailboxes:'Enterprise mail',mailsecurity:'Mail security',health:'Certificate health',
  alerts:'Alerts',jobs:'Jobs',audit:'Audit',endpoints:'Endpoint management',databases:'Database center',recovery:'Disaster recovery'};
 function navTitle(k){return t(k==='home'?'运维概览':pages[k][0],names[k])}
 function labels(){
  document.documentElement.lang=language;
  document.title='TrustForge · '+t('统一工作台','Workspace');
  for(const id of ['lang','language'])$('#'+id).textContent=t('English','简体中文');
  $('#welcome').textContent=t('欢迎使用 TrustForge','Welcome to TrustForge');
  $('.eyebrow').textContent='TRUSTFORGE   /   '+t('内网服务','INTRANET');
  $('.intro h1').textContent=t('统一工作台','Workspace');
  $('.intro p').textContent=t('使用一个账号访问内网应用、个人中心与运维工具。','One account for your applications, profile and operations.');
  $('#status').textContent=t('请使用统一账号登录。','Sign in with your organization account.');
  $('#sso').textContent=t('统一登录','Sign in');
  $('#profile').textContent=t('个人中心','My account');
  $('#logout').textContent=t('退出登录','Sign out');
  $('#reload').textContent=t('刷新','Refresh');
 }
 function tools(){
  const ca='https://'+config.ca;
  return '<section class="panel account-box"><h2>'+t('企业终端','Enterprise endpoint')+'</h2><p>'+t('首次接入请使用 IT 通知中的通用安装包。安装窗口提示配对时，生成配对码并粘贴到本机安装窗口。将电脑名和设备编号私发给 IT 审批。','Use the shared installer verified with IT. When prompted, generate a code and paste it into Setup on this PC. Send IT your PC name and device ID privately for approval.')+'</p>'+btn('pairPC',t('生成设备配对码','Generate pairing code'),'','primary')+'<p>'+t('已信任本工作台也可下载个人安装包，24 小时内有效，请勿转发。','Alternatively use the personal installer within 24 hours. Do not share it.')+'</p>'+btn('employeeSetup',t('下载 Windows 安装程序','Download for Windows'),'','primary')+'</section><section class="panel account-box"><h2>'+t('内网根证书','Internal root CA')+'</h2><p>'+
   t('安装前请向管理员核对 SHA-256 指纹。','Verify the SHA-256 fingerprint with your administrator before installation.')+
   '</p><div class="tools">'+link(ca+'/root.cer','DER · Windows')+link(ca+'/root.crt','PEM · Linux')+link(ca+'/',t('安装说明 ↗','Instructions ↗'))+'</div></section>';
 }
 function link(url,title){return '<a target="_blank" rel="noopener noreferrer" href="'+esc(url)+'">'+esc(title)+'</a>'}
 function content(me){
  const mailboxNotice={
   access:t('请联系管理员开通邮箱权限，获批后刷新权限。','Ask IT for email access, then refresh access.'),
   unverified:t('请联系管理员核实企业邮箱归属。','Ask IT to verify your corporate email address.'),
   frozen:t('邮箱已冻结，请联系管理员。','Your mailbox is frozen. Contact IT.'),
   missing:t('邮箱尚未开通，请联系管理员。','Ask IT to provision your mailbox.'),
   review:t('请联系管理员核对邮箱绑定。','Ask IT to check your mailbox binding.')
  }[me.mailbox];
  const items=apps(me.roles,config.zone).filter(([key])=>key!=='mail'||!mailboxNotice);
  if(page==='desk'){
   const cards=items.map(([key,title,product,url])=>'<a class="launch '+key+'" target="_blank" rel="noopener noreferrer" href="'+esc(url)+'">'+
    icon(key)+'<span><strong>'+esc(title)+'</strong><small>'+product+'</small></span><b>↗</b></a>');
   const owner=me.roles.includes('SuperAdmin');
   const manage=me.roles.includes('PlatformAdmin')&&me.mailAdminDomain;
   if(mailboxNotice&&!(me.mailbox==='access'&&(owner||manage||me.roles.includes('MailboxAdmin'))))
    cards.unshift('<div class="launch mail" aria-disabled="true">'+icon('mail')+'<span><strong>'+t('个人邮箱','Personal email')+'</strong><small>'+esc(owner?t('请在企业邮箱管理核对个人邮箱状态。','Review personal mailbox status in Enterprise mail.'):mailboxNotice)+'</small></span></div>');
   if(manage)
    cards.unshift('<a class="launch mail" target="_blank" rel="noopener noreferrer" href="https://mail.'+esc(manage)+'/admin/">'+icon('mail')+'<span><strong>'+t('Mailnora 管理后台','Mailnora administration')+'</strong><small>'+t('管理邮箱、容量和账号','Manage mailboxes, quotas and accounts')+'</small></span><b>↗</b></a>');
   else if(owner||me.roles.includes('MailboxAdmin'))
    cards.unshift('<button class="launch mail" data-action="go" data-id="mailboxes">'+icon('mail')+'<span><strong>'+t('企业邮箱管理','Enterprise mail')+'</strong><small>'+t('查看接入状态与权限','Review integration and access')+'</small></span><b>→</b></button>');
   if(menu(me.roles).includes('home'))cards.push('<button class="launch" data-action="go" data-id="home">'+icon('server')+'<span><strong>'+navTitle('home')+'</strong><small>TrustForge</small></span><b>→</b></button>');
   return '<section class="greeting"><small>'+esc(config.zone)+'</small><h2>'+t('你好，','Welcome, ')+esc(me.name)+'</h2><p>'+
    t('在这里打开已授权的应用，或在个人中心管理账号。','Open your applications or manage your account.')+'</p></section><h2>'+t('我的应用','My applications')+'</h2><div class="launches">'+
    (cards.join('')||'<p>'+t('尚未分配应用，请联系管理员。','No applications assigned. Contact your administrator.')+'</p>')+'</div>'+tools();
  }
  const account=config.issuer+'/account/?kc_locale='+language;
  return '<section class="panel account-box"><h2>'+esc(me.name)+'</h2><p>'+esc(me.email||'—')+'</p><div class="tools">'+
   btn('password',t('修改密码','Change password'),'','primary')+btn('authorize',t('刷新权限','Refresh access'))+
   link(account,t('账户资料 ↗','Account details ↗'))+link(account+'#/account-security/device-activity',t('登录设备 ↗','Devices ↗'))+'</div></section>'+tools();
 }
 function fail(){
  reset();$('#signin output').textContent=t('无法打开工作台，请重新登录或联系管理员。','Workspace unavailable. Sign in again or contact your administrator.');
 }
 async function authorize(password=false){
  if(!config)return location.reload();
  const verifier=random(),state=random();
  const digest=await crypto.subtle.digest('SHA-256',new TextEncoder().encode(verifier));
  sessionStorage.setItem(pendingKey,JSON.stringify({state,verifier,created:Date.now(),issuer:config.issuer}));
  const query=new URLSearchParams({client_id:client,redirect_uri:location.origin+'/',response_type:'code',
   response_mode:'fragment',scope:'openid email profile',state,code_challenge:encode(new Uint8Array(digest)),
   code_challenge_method:'S256',ui_locales:language});
  if(password)query.set('kc_action','UPDATE_PASSWORD');
  location.replace(endpoint('auth')+'?'+query);
 }
 async function start(){
  labels();
  $('#lang').onclick=$('#language').onclick=()=>{
   language=t('en','zh-CN');localStorage.setItem('tf.language',language);labels();
   if(session)load().catch(e=>toast(e.message));
  };
  $('#sso').hidden=false;
  $('#sso').onclick=()=>authorize().catch(fail);
  const params=new URLSearchParams(location.hash.slice(1));
  history.replaceState(null,'','/');
  const response=await fetch('/config.json',{cache:'no-store',redirect:'error'});
  if(!response.ok)throw Error();
  config=await response.json();
  if(location.origin!=='https://portal.'+config.zone||!config.issuer.startsWith('https://'))throw Error();
  const pending=JSON.parse(sessionStorage.getItem(pendingKey)||'null');
  sessionStorage.removeItem(pendingKey);
  if(params.has('code')||params.has('error')){
   if(!pending||pending.issuer!==config.issuer||Date.now()-pending.created>600000||
    pending.state!==params.get('state')||!params.get('code')||params.has('error')||
    (params.has('iss')&&params.get('iss')!==config.issuer))throw Error();
   session=await login({sso:true,code:params.get('code'),verifier:pending.verifier});
  }else session=await login({restore:true});
  if(!session){$('#login').hidden=false;return}
  page=sessionStorage.getItem('trustforge.page')||'desk';
  await load();
 }
 async function logout(){
  reset();
  try{await login({logout:true})}
  finally{location.replace(endpoint('logout')+'?'+new URLSearchParams({client_id:client,post_logout_redirect_uri:location.origin+'/',ui_locales:language}))}
 }
 window.addEventListener('pageshow',event=>{if(event.persisted)location.reload()});
 return {start,fail,logout,authorize,menu,apps,navTitle,content,t};
})();
