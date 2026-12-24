'use strict';
const el=id=>document.getElementById(id);
const client='tf-portal', redirect=location.origin+'/', pendingKey='tf.portal.pending';
let language=localStorage.getItem('tf.language') || (navigator.language.startsWith('zh')?'zh-CN':'en');
let config, user, expires, timer, signedOut=false;
const t=(cn,en)=>language==='en'?en:cn;
const label=(id,cn,en)=>el(id).textContent=t(cn,en);
const base64=bytes=>btoa(String.fromCharCode(...bytes)).replaceAll('+','-').replaceAll('/','_').replace(/=+$/,'');
const random=()=>base64(crypto.getRandomValues(new Uint8Array(32)));
const endpoint=path=>config.issuer+'/protocol/openid-connect/'+path;
async function json(url,options={}){
 const response=await fetch(url,{...options,credentials:'omit',redirect:'error',cache:'no-store'});
 if(!response.ok)throw Error();
 return response.json();
}
async function authorize(changePassword=false){
 const verifier=random(),state=random();
 const hash=await crypto.subtle.digest('SHA-256',new TextEncoder().encode(verifier));
 sessionStorage.setItem(pendingKey,JSON.stringify({state,verifier,created:Date.now()}));
 const args=new URLSearchParams({client_id:client,redirect_uri:redirect,response_type:'code',
  response_mode:'fragment',scope:'openid email profile',state,code_challenge:base64(new Uint8Array(hash)),
  code_challenge_method:'S256',ui_locales:language});
 if(changePassword)args.set('kc_action','UPDATE_PASSWORD');
 location.replace(endpoint('auth')+'?'+args);
}
function tile(name,domain,path,icon){
 const a=document.createElement('a'),hint=document.createElement('small');
 const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
 const line=document.createElementNS(svg.namespaceURI,'path');
 svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');
 line.setAttribute('d',icon);svg.append(line);
 a.href='https://'+domain+path;
 hint.textContent=domain;
 a.append(svg,name,hint);el('grid').append(a);
}
function render(){
 document.documentElement.lang=language;
 document.title=t('统一应用门户','Application portal')+' · TrustForge';
 label('lang','English','简体中文');label('logout','退出','Sign out');
 label('login','单点登录','Sign in');label('refresh','刷新权限','Refresh access');
 label('apps','我的应用','My applications');label('profile','个人中心','My account');
 label('password','修改密码','Change password');label('account','账户资料','Account details');
 label('devices','登录设备','Device activity');
 el('title').textContent=user?t('你好，','Welcome, ')+user.preferred_username:t('统一应用门户','Application portal');
 el('workspace').hidden=el('logout').hidden=!user;
 el('login').hidden=!!user;
 el('grid').replaceChildren();el('info').replaceChildren();
 if(!user){
  if(signedOut)label('status','已退出登录。','Signed out.');
  else label('status','登录后查看你有权使用的应用。','Sign in to see your applications.');
  return;
 }
 label('status','选择应用，使用统一身份继续访问。','Choose an application to continue with single sign-on.');
 const {zone,api,ca,issuer}=config;
 const roles=new Set(user.portal_roles||[]);
 if(roles.has('tf-access-nextcloud'))tile('Nextcloud','nextcloud.'+zone,'/','M6 18a5 5 0 0 1-1-10A7 7 0 0 1 19 10a4 4 0 0 1-1 8z');
 if(roles.has('tf-access-stalwart'))tile(t('Mailnora 邮诺','Mailnora'),'mail.'+zone,'/account/','M2 5h20v14H2zM2 5l10 8 10-8');
 if(roles.has('tf-access-technitium'))tile(t('高级 DNS 控制台','Technitium DNS'),'dns.'+zone,'/sso/login','M2 12a10 10 0 1 0 20 0 10 10 0 1 0-20 0M2 12h20M12 2q-9 10 0 20 9-10 0-20');
 if(['PlatformAdmin','CertificateOperator','Auditor'].some(r=>roles.has(r)))
  tile(t('管理后台','Admin console'),api,'/#sso=portal','M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z');
 tile(t('证书中心','Certificates'),ca,'/','M12 2L3 6v6q0 6 9 10 9-4 9-10V6zM8 12l3 3 5-6');
 for(const item of [t('用户名','Username')+' · '+user.preferred_username,t('邮箱','Email')+' · '+(user.email||'—')]){
  const span=document.createElement('span');span.textContent=item;el('info').append(span);
 }
 const account=issuer+'/account/?kc_locale='+language;
 el('account').href=account;el('devices').href=account+'#/account-security/device-activity';
}
function fail(){
 user=null;render();
 label('status','登录未完成，请重新登录或联系管理员。','Sign-in failed. Retry or contact your administrator.');
}
async function start(){
 const params=new URLSearchParams(location.hash.slice(1));
 history.replaceState(null,'','/');
 config=await json('/config.json');el('zone').textContent=config.zone;
 const pending=JSON.parse(sessionStorage.getItem(pendingKey)||'null');
 sessionStorage.removeItem(pendingKey);
 if(!params.size){
  if(sessionStorage.getItem('tf.resume'))return authorize();
  render();return;
 }
 sessionStorage.removeItem('tf.resume');
 if(!pending||Date.now()-pending.created>600000||pending.state!==params.get('state')||
   !params.get('code')||params.has('error')||(params.has('iss')&&params.get('iss')!==config.issuer))throw Error();
 const tokens=await json(endpoint('token'),{method:'POST',body:new URLSearchParams({
  client_id:client,grant_type:'authorization_code',code:params.get('code'),
  redirect_uri:redirect,code_verifier:pending.verifier})});
 user=await json(endpoint('userinfo'),{headers:{Authorization:'Bearer '+tokens.access_token}});
 if(!user.sub||!user.preferred_username)throw Error();
 sessionStorage.setItem('tf.resume','1');
 expires=Date.now()+tokens.expires_in*1000;
 timer=setTimeout(()=>{user=null;render()},tokens.expires_in*1000);
 render();
}
el('lang').onclick=()=>{language=t('en','zh-CN');localStorage.setItem('tf.language',language);render()};
el('login').onclick=el('refresh').onclick=()=>config?authorize().catch(fail):location.reload();
el('password').onclick=()=>authorize(true).catch(fail);
el('logout').onclick=()=>{
 clearTimeout(timer);user=null;signedOut=true;sessionStorage.removeItem('tf.resume');render();
 location.replace(endpoint('logout')+'?'+new URLSearchParams({client_id:client,post_logout_redirect_uri:redirect,ui_locales:language}));
};
window.addEventListener('pageshow',e=>{if(e.persisted||(user&&Date.now()>=expires))location.reload()});
start().catch(fail);
