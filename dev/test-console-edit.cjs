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
    await vm.runInContext(`users={rows:[{id:"test",username:"xiaoming",enabled:true}]};
      api=async()=>({state:{onboarding:{address:"192.168.77.11",portal:"https://portal.corp.test",sha256:"ab".repeat(32)}}});
      act("onboard","test")`,context);
    assert.match(fields,/xiaoming/);
    assert.match(fields,/192\.168\.77\.11/);
    assert.ok(fields.includes("ab".repeat(32)));
    assert.ok(!fields.includes("invite="));
    assert.ok(!('name' in sent));
    vm.runInContext("model={inventory:{archives:[]}}; resourceScan={rows:[{id:'fixture',status:'ok',zone:'example.internal',value:service.host}]}",context);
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
