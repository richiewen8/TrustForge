// Run with node dev/test-console-edit.cjs, without a live server or credentials.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const read = file => fs.readFileSync(file, 'utf8');

async function editTest() {
    const service = {id:'fixture', name:'A & "B"', owner:'ops', environment:'prod',
        host:'10.0.0.15', port:22, sans:['mail.example.internal'], updatedAt:'2026-12-24T11:22:33.123456Z',
        enabled:true, renewalEnabled:true, renewalLeadTime:'30.00:00:00'};
    let sent, fields, submit;
    const context = vm.createContext({
        location:{protocol:'https:'}, document:{querySelector:()=>({})}, service,
        capture:(title,html,label,run)=>{fields=html;submit=run},
        send:async (path,method,body)=>{sent={path,method,...body}}
    });
    vm.runInContext(read('TrustForge.Api/Console/console.js').replace('\nstart();','\n'),context);
    const notices=[];
    context.notifySync=message=>notices.push(message);
    vm.runInContext("session={access:'fixture',until:Date.now()+60000}; toast=notifySync",context);
    for (const body of [null,'  ',JSON.stringify({queued:true})]) {
        context.fetch=async (url,init)=>{
            assert.equal(url,'/api/v1/admin/mailboxes/sync');
            assert.equal(init.method,'POST');
            return new Response(body,{status:202});
        };
        await vm.runInContext("act('mailSync')",context);
    }
    assert.equal(notices.length,3);
    assert.match(notices[0],/已请求同步|Sync requested/);
    context.fetch=async()=>new Response('{"error":"credentials"}',{status:409});
    await assert.rejects(vm.runInContext("act('mailSync')",context),/credentials/);
    context.fetch=async()=>new Response('{',{status:202});
    await assert.rejects(vm.runInContext("act('mailSync')",context),/同步响应格式异常|Invalid sync response/);
    assert.equal(notices.length,3);
    console.log('PASS mailbox sync acknowledgement and error handling');
    const link=vm.runInContext("page='home';sidebarLink('home','A & B')",context);
    assert.match(link,/aria-current="page"/);
    assert.match(link,/title="A &amp; B" aria-label="A &amp; B"/);
    assert.equal(vm.runInContext("teamName({name:'stalwart'})",context),'Mailnora');
    assert.equal(vm.runInContext("applications.stalwart",context),'Mailnora');
    await vm.runInContext("services=[service]; modal=capture; api=send; act('edit',service.id)",context);
    assert.match(fields,/A &amp; &quot;B&quot;/);
    assert.match(fields,/value="43200"/);
    const form={name:' Mailnora ', owner:'邮件管理员',environment:'测试',enabled:'yes',renew:'yes',lead:'43200'};
    await assert.rejects(()=>submit({...form,name:'  '}));
    assert.equal(sent,undefined);
    await submit(form);
    assert.deepEqual(sent,{method:'PUT',path:'services/fixture/settings',name:'Mailnora',owner:form.owner,
        environment:form.environment,enabled:true,renewalEnabled:true,leadMinutes:43200,updatedAt:service.updatedAt});
    await vm.runInContext("act('settings',service.id)",context);
    await submit({...form,renew:'no'});
    assert.equal(sent.renewalEnabled,false);
    await vm.runInContext("act('newuser')",context);
    assert.doesNotMatch(fields,/name="password"/);
    assert.doesNotMatch(fields,/name="enableMailbox"/);
    await vm.runInContext("users={mailConfigured:true};act('newuser')",context);
    assert.match(fields,/name="enableMailbox" checked/);
    assert.doesNotMatch(fields,/name="verifyCorporateEmail"[^>]*checked/);
    const nodes={'#edit':{querySelector:()=>({})}};
    context.document.querySelector=k=>nodes[k]??={};
    let copied;
    context.navigator={clipboard:{writeText:async value=>{copied=value}}};
    context.fixture=async path=>path==='admin/ca-lifecycle'?{state:{onboarding:{address:'192.168.77.11',portal:'https://portal.corp.test',sha256:'ab'.repeat(32)}}}:{temporaryPassword:'TestOnly!456',assigned:true};
    vm.runInContext("api=fixture",context);
    (await submit({username:'xiaoming'}))();
    assert.ok(!nodes['#copyText'].value.includes('TestOnly!456'));
    await nodes['#fields [data-action="copyWelcome"]'].onclick();
    for(const value of ['TestOnly!456','xiaoming','192.168.77.11','https://portal.corp.test','ab'.repeat(32)])assert.ok(copied.includes(value));
    vm.runInContext("api=send",context);
    await vm.runInContext("users={teams:[{id:'empty',name:'unused',apps:[]},{id:'system',reserved:true},{id:'used',apps:['nextcloud']}]};act('removeTeam','empty')",context);
    assert.match(fields,/unused/);
    await submit();
    assert.equal(sent.method,'DELETE');
    assert.equal(sent.path,'admin/groups/empty?name=unused');
    await assert.rejects(vm.runInContext("act('removeTeam','system')",context));
    await assert.rejects(vm.runInContext("act('removeTeam','used')",context));
    await vm.runInContext(`users={rows:[{id:"test",username:"xiaoming",enabled:true}]};
      api=async()=>({state:{onboarding:{address:"192.168.77.11",portal:"https://portal.corp.test",sha256:"ab".repeat(32)}}});
      act("onboard","test")`,context);
    assert.match(fields,/xiaoming/);
    assert.match(fields,/192\.168\.77\.11/);
    assert.ok(fields.includes("ab".repeat(32)));
    assert.ok(!fields.includes("invite="));
    assert.ok(!fields.includes('TestOnly!456'));
    assert.match(fields,/notice-text/);
    assert.equal(submit,undefined);
    await vm.runInContext("api=fixture;users.rows[0].canReissue=true;act('onboard','test')",context);
    await assert.rejects(()=>submit({}));
    copied='';
    (await submit({confirm:'on'}))();
    await nodes['#fields [data-action="copyWelcome"]'].onclick();
    assert.ok(copied.includes('TestOnly!456') && copied.includes('xiaoming') && copied.includes('192.168.77.11'));
    await assert.rejects(vm.runInContext("users.rows[0].onboardingComplete=true; act('onboard','test')",context));
    assert.ok(!('name' in sent));
    vm.runInContext("model={inventory:{archives:[]}}; resourceScan={rows:[{id:'fixture',status:'ok',zone:'example.internal',value:service.host}]}",context);
    await vm.runInContext("api=send;act('renameUser','test')",context);
    await submit({newUsername:'new-login'});
    assert.equal(sent.newUsername,'new-login');
    await assert.rejects(vm.runInContext("act('deleteUser','test')",context));
    await vm.runInContext("users.rows[0].enabled=false;act('deleteUser','test')",context);
    await assert.rejects(()=>submit({confirm:'wrong'}));
    await submit({confirm:'xiaoming'});
    assert.equal(sent.path,'admin/users/test?username=xiaoming');
    const controls={type:{value:'A'},value:{},preference:{}};
    nodes['#edit'].elements=controls;
    await vm.runInContext("zone='corp.test';records=[{name:zone,type:'MX',preference:10,value:'mail.corp.test',ttl:300}];act('add','')",context);
    assert.match(fields,/value="MX"/);
    assert.ok(controls.preference.disabled);
    controls.type.value='MX';controls.type.onchange();
    assert.equal(controls.preference.disabled,false);
    await submit({type:'MX',host:'@',preference:'0',value:'mx.corp.test',ttl:'300'});
    assert.equal(sent.preference,0);assert.equal(sent.name,'corp.test');
    await vm.runInContext("act('update','0')",context);
    await submit({preference:'20',value:'mx.corp.test',ttl:'300'});
    assert.equal(sent.previousPreference,10);assert.equal(sent.preference,20);
    await vm.runInContext("act('delete','0')",context);
    await submit({});
    assert.equal(sent.preference,10);assert.equal(sent.value,'mail.corp.test');
    await vm.runInContext("act('life-archive',service.id)",context);
    assert.match(fields,/归档并删除解析/);
    await assert.rejects(()=>submit({confirm:'other'}));
    context.sendChange=async(path,method,body)=>{sent={path,method,...body};return {message:'ok'}};
    vm.runInContext('api=sendChange',context);
    await submit({confirm:service.name,choice:'detach'});
    assert.equal(sent.action,'detach');
    assert.equal(sent.expected,service.host);
    assert.equal(sent.updatedAt,service.updatedAt);
    assert.equal(sent.path,'admin/services/lifecycle');
    vm.runInContext("model.inventory.archives.push({id:service.id})",context);
    assert.equal(vm.runInContext("currentServices().length",context),0);
}

function dnsTest() {
    const source = read('DnsServerCore/www/js/main.js');
    const redirects=[];
    const memory = new Map();
    const stub=new Proxy({}, {get:()=>()=>stub});
    const ctx = vm.createContext({
        $:()=>stub, hideAlert(){}, localStorage:{removeItem(){}}, refreshTimerHandle:null,sessionData:null,
        document:{body:{classList:stub}},
        sessionStorage:{getItem:k=>memory.get(k),setItem:(k,v)=>memory.set(k,v)},
        location:{protocol:'https:',replace:path=>redirects.push(path)},
        HTTPRequest:({success})=>success({ssoEnabled:true,preferSso:true})
    });
    vm.runInContext(source.slice(source.indexOf('function showPageLogin('),source.indexOf('function showPageMain(')),ctx);
    ctx.showPageLogin(false,false);
    ctx.showPageLogin();
    assert.equal(redirects.length,0);
    ctx.showPageLogin(true,true);
    ctx.showPageLogin(true,true);
    assert.deepEqual(redirects,['/sso/login']);
}

editTest().then(()=>{dnsTest();console.log('Console edit and DNS redirect tests passed')});
