#!/usr/bin/env bash
# Shared helper functions for TrustForge bare-metal operational scripts.
# Sourced by install.sh companion scripts; do not execute directly.

tf_log() { printf '%s %s\n' "[$(date -u +%H:%M:%S)]" "$*"; }
tf_ok() { printf '  PASS  %s\n' "$*"; }
tf_hint() { printf '  NOTE  %s\n' "$*"; }
tf_die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

tf_require_root() {
    [[ $EUID -eq 0 ]] || tf_die "run as root (or sudo)."
}

tf_require_supported_host() {
    local id="" version=""
    [[ -r /etc/os-release ]] || tf_die "/etc/os-release is unreadable; cannot identify OS."
    # shellcheck disable=SC1091
    id=$(. /etc/os-release && printf '%s' "${ID:-}")
    # shellcheck disable=SC1091
    version=$(. /etc/os-release && printf '%s' "${VERSION_ID:-}")
    [[ ( $id == debian && $version == 13 ) || ( $id == ubuntu && $version == 26.04 ) ]] ||
        tf_die "unsupported OS ($id $version): Debian 13 or Ubuntu 26.04 LTS is required."
}

# Previously installed helpers still use this name.
tf_require_ubuntu_2604() { tf_require_supported_host; }

tf_wait_for() {
    local desc=$1 attempts=$2
    shift 2
    local i
    for ((i = 1; i <= attempts; i++)); do
        "$@" >/dev/null 2>&1 && return 0
        sleep 2
    done
    printf 'timed out waiting for: %s\n' "$desc" >&2
    return 1
}

# Safely reads a value from systemd EnvironmentFile without executing ';' as shell commands.
tf_env_get() {
    local file=$1 key=$2
    [[ -r $file ]] || return 1
    python3 -c '
import sys
path, target = sys.argv[1], sys.argv[2]
with open(path, encoding="utf-8") as f:
    for line in f:
        s = line.rstrip("\r\n")
        if not s or s.startswith("#") or "=" not in s:
            continue
        k, v = s.split("=", 1)
        if k == target:
            print(v)
            sys.exit(0)
sys.exit(1)
' "$file" "$key"
}

# Updates or appends KEY=VALUE in a systemd EnvironmentFile preserving comments and permissions.
tf_env_set() {
    local file=$1 key=$2 val=$3
    [[ -f $file ]] || tf_die "env file does not exist: $file"
    python3 -c '
import os, sys, tempfile
path, key, val = sys.argv[1], sys.argv[2], sys.argv[3]
with open(path, encoding="utf-8") as f:
    lines = f.read().splitlines(keepends=True)

found = False
out = []
for line in lines:
    stripped = line.rstrip("\r\n")
    if stripped and not stripped.startswith("#") and "=" in stripped:
        k, _ = stripped.split("=", 1)
        if k == key:
            out.append(f"{key}={val}\n")
            found = True
            continue
    out.append(line)

if not found:
    if out and not out[-1].endswith("\n"):
        out[-1] += "\n"
    out.append(f"{key}={val}\n")

mode = os.stat(path).st_mode & 0o777
fd, tmp = tempfile.mkstemp(prefix=".tf-env-", dir=os.path.dirname(path))
try:
    with os.fdopen(fd, "w", encoding="utf-8") as f:
        f.writelines(out)
    os.chmod(tmp, mode)
    os.replace(tmp, path)
finally:
    if os.path.exists(tmp):
        os.unlink(tmp)
' "$file" "$key" "$val"
}

tf_json_get() {
    python3 -c '
import json, sys
value = json.load(sys.stdin)
for key in sys.argv[1].split("."):
    if isinstance(value, list):
        value = value[int(key)]
    else:
        value = value[key]
print(value if not isinstance(value, (dict, list)) else json.dumps(value))
' "$1"
}

# Keep the bootstrap admin password outside the application service account.
tf_setup_console_users() {
    python3 - "$1" <<'PY'
from pathlib import Path
import json, os, grp, sys, tempfile, urllib.request, urllib.parse, urllib.error

root = Path('/etc/trustforge/secrets')
values = dict(line.split('=', 1) for line in (root / 'oidc-credentials.env').read_text().splitlines() if '=' in line)
base = 'http://127.0.0.1:' + str(int(sys.argv[1]))
client = urllib.request.build_opener(urllib.request.ProxyHandler({}))

def token(realm, form):
    url = base + '/realms/' + realm + '/protocol/openid-connect/token'
    try:
        with client.open(url, urllib.parse.urlencode(form).encode(), timeout=12) as result:
            return json.load(result)['access_token']
    except urllib.error.HTTPError as exc:
        sys.exit(f"Keycloak {realm}/{form['client_id']} 获取令牌失败，HTTP {exc.code}")

if 'TF_KC_PROVISIONER_SECRET' in values:
    admin = token('trustforge-dev', dict(grant_type='client_credentials', client_id='tf-provisioner',
        client_secret=values['TF_KC_PROVISIONER_SECRET']))
else:
    admin = token('master', dict(grant_type='password', client_id='admin-cli',
        username=values['KC_BOOTSTRAP_ADMIN_USERNAME'], password=values['KC_BOOTSTRAP_ADMIN_PASSWORD']))

def request(path, data=None, bearer=admin, method=None):
    req = urllib.request.Request(base + '/admin/realms/trustforge-dev/' + path,
        data=None if data is None else json.dumps(data).encode(), method=method,
        headers={'Authorization': 'Bearer ' + bearer, 'Content-Type': 'application/json'})
    try:
        with client.open(req, timeout=12) as response:
            raw = response.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as exc:
        identity = 'provisioner' if bearer == admin else 'trustforge-users'
        sys.exit(f"Keycloak {identity} {req.get_method()} {path} 失败，HTTP {exc.code}")

name = 'trustforge-users'
existing = request('clients?clientId=' + name)
if not existing:
    request('clients', dict(clientId=name, enabled=True, protocol='openid-connect', publicClient=False,
        serviceAccountsEnabled=True, standardFlowEnabled=False, directAccessGrantsEnabled=False,
        fullScopeAllowed=True, attributes={'trustforge.managed':'true'},
        protocolMappers=[dict(name='realm-management access', protocol='openid-connect',
            protocolMapper='oidc-usermodel-client-role-mapper', config={
                'usermodel.clientRoleMapping.clientId':'realm-management',
                'claim.name':'resource_access.realm-management.roles', 'jsonType.label':'String',
                'multivalued':'true','access.token.claim':'true','id.token.claim':'false'})]))
    existing = request('clients?clientId=' + name)
cid = existing[0]['id']
details = request('clients/' + cid)
if details.get('attributes', {}).get('trustforge.managed') != 'true' or details.get('publicClient') or not details.get('serviceAccountsEnabled'):
    sys.exit('Refusing to grant roles to an unmanaged Keycloak client.')

# Keycloak 26.8 checks both the admin audience and scope on every Admin REST call.
# Assign the default on every install path, including a retry after client creation.
scope_name = 'kc-admin-api'
def admin_scope():
    return next((s for s in request('client-scopes') if s['name'] == scope_name), None)

scope = admin_scope()
if scope is None:
    # A realm imported with an explicit clientScopes list can lack built-in scopes.
    request('client-scopes', dict(name=scope_name, protocol='openid-connect',
        attributes={'include.in.token.scope':'true', 'display.on.consent.screen':'false'}))
    scope = admin_scope()
if not scope or scope.get('protocol') != 'openid-connect':
    sys.exit('Keycloak 缺少有效的 kc-admin-api 客户端作用域')
scope_id = scope['id']
mappers = 'client-scopes/' + scope_id + '/protocol-mappers/models'
if not any(m['protocolMapper'] == 'oidc-admin-api-audience-mapper' for m in request(mappers)):
    request(mappers, dict(name='Admin API Audience', protocol='openid-connect',
        protocolMapper='oidc-admin-api-audience-mapper',
        config={'access.token.claim':'true', 'introspection.token.claim':'true',
                'lightweight.claim':'true'}))
defaults = 'clients/' + cid + '/default-client-scopes'
if not any(s['id'] == scope_id for s in request(defaults)):
    request(defaults + '/' + scope_id, method='PUT')
print('  PASS  trustforge-users 已配置 kc-admin-api')
uid = request('clients/' + cid + '/service-account-user')['id']
management = request('clients?clientId=realm-management')[0]['id']
roles = [request('clients/' + management + '/roles/' + role) for role in ('manage-users','view-realm','query-users','query-groups')]
request('users/' + uid + '/role-mappings/clients/' + management, roles)
secret = request('clients/' + cid + '/client-secret')['value']
access = token('trustforge-dev', dict(grant_type='client_credentials', client_id=name, client_secret=secret))
request('users?max=1', bearer=access)
request('roles/Auditor', bearer=access)
print('  PASS  服务账号已通过用户和角色访问检查')
with tempfile.NamedTemporaryFile('w', dir=root, delete=False) as output:
    output.write(secret)
    os.fchown(output.fileno(), 0, grp.getgrnam('trustforge').gr_gid)
    os.fchmod(output.fileno(), 0o640)
os.replace(output.name, root / 'console-users')
PY
    tf_env_set "$2" Console__UserAdminSecretRef secret://file//etc/trustforge/secrets/console-users
    tf_ok "Keycloak user management connected"
}

tf_install_identity_tool() {
    install -d -m 0755 /usr/local/sbin
    ln -sfn "$1/trustforge-identity.py" /usr/local/sbin/trustforge-identity
    python3 -I "$1/trustforge-identity.py" prepare
}

tf_detect_primary_ip() {
    if [[ -n ${TF_INSTALL_IP:-} ]]; then
        ip -o -4 address show up scope global | awk '{split($4, a, "/"); print a[1]}' |
            grep -Fx -- "$TF_INSTALL_IP" || tf_die "TF_INSTALL_IP must be assigned to an active interface."
        return
    fi
    ip -4 route get 1.1.1.1 2>/dev/null | awk '{for (i=1;i<=NF;i++) if ($i=="src") {print $(i+1); exit}}' || true
}
