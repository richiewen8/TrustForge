// Browser-independent contract tests for authorization-driven tiles and language changes.
const vm = require('node:vm');
const fs = require('node:fs');
const assert = require('node:assert/strict');
function node(){
 return {children:[],append(...nodes){this.children.push(...nodes)},replaceChildren(){this.children=[]},setAttribute(){}};
}
const elements = {};
const get=id=>elements[id]??=node();
const context=vm.createContext({
 document:{getElementById:get,createElement:node,createElementNS:node,documentElement:{}},
 window:{addEventListener(){}},location:{origin:'https://portal.lan.test',hash:''},
 navigator:{language:'zh-CN'},history:{replaceState(){}},localStorage:{getItem(){},setItem(){}},
 URLSearchParams, fetch:()=>new Promise(()=>{})
});
const run=source=>vm.runInContext(source,context);
run(fs.readFileSync('deploy/bare-metal/portal/portal.js','utf8'));
run("config={zone:'lan.test',api:'admin.lan.test',ca:'ca.lan.test',issuer:'https://id.lan.test/realms/trustforge-dev'}; render()");
assert.equal(get('workspace').hidden,true);
const tiles=roles=>{
 context.testRoles=roles;
 run("user={preferred_username:'venti',portal_roles:testRoles}; render()");
 return get('grid').children.map(a=>a.href);
};
assert.deepEqual(tiles([]),['https://ca.lan.test/']);
assert.deepEqual(tiles(['tf-access-nextcloud']),['https://nextcloud.lan.test/','https://ca.lan.test/']);
assert.equal(get('profile').textContent,'个人中心');
get('lang').onclick();
assert.equal(get('profile').textContent,'My account');
assert.deepEqual(tiles(['tf-access-stalwart','tf-access-technitium','Auditor']),
 ['https://mail.lan.test/account/','https://dns.lan.test/sso/login','https://admin.lan.test/#sso=portal','https://ca.lan.test/']);
assert.equal(get('grid').children[0].children[1],'Mailnora');
get('lang').onclick();
assert.equal(get('grid').children[0].children[1],'Mailnora 邮诺');
assert.deepEqual(tiles(['unknown']),['https://ca.lan.test/']);
console.log('Portal visibility and language tests passed');
