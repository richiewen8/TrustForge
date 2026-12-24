#!/usr/bin/env bash
# Local recovery for v0.1.1 when expired HTTPS prevents access to the console.
set -euo pipefail
case ${1:-recover} in
    status|recover) mode=${1:-recover} ;;
    *) echo '用法：sudo bash recover-login-tls.sh [status|recover]'; exit 2 ;;
esac
[[ $EUID == 0 ]] || { echo '请用 sudo bash 执行'; exit 1; }
cd /
base=/var/lib/trustforge
ca=/etc/trustforge/secrets/root_ca.crt
db() { runuser -u postgres -- psql -X -v ON_ERROR_STOP=1 -P pager=off -d trustforge "$@"; }
if [[ $mode == status ]]; then
    date -u
    stat -c '%U:%G %a %n' "$base"
    db -c "SELECT s.name,v.certificate_not_after,s.renewal_enabled,s.renewal_lead_time,
            last_job.state,last_job.finished_at,left(last_job.failure_summary,180) AS error
        FROM managed_services s
        LEFT JOIN deployment_versions v ON v.service_id=s.id AND v.status='Active'
        LEFT JOIN LATERAL (SELECT state,finished_at,failure_summary FROM certificate_jobs
            WHERE service_id=s.id ORDER BY created_at DESC LIMIT 1) last_job ON true ORDER BY s.name"
    for name in oidc api; do
        openssl x509 -in "/etc/nginx/trustforge/$name/current/chain.pem" -noout -subject -dates
    done
    exit 0
fi
for unit in trustforge nginx step-ca keycloak; do
    systemctl is-active --quiet "$unit" || { echo "$unit 未运行"; exit 1; }
done
nginx -t
for path in "$base" "$base"/{state,jobs,releases,artifacts,enrollment}; do
    [[ ! -L $path ]] || { echo "异常符号链接 $path"; exit 1; }
done
[[ -d $base/state && -r $ca ]]
db -Atc 'SELECT count(*) FROM certificate_jobs' >/dev/null
install -d -o root -g trustforge -m 0750 "$base"
install -d -o trustforge -g trustforge -m 0750 "$base/artifacts"
install -d -o trustforge -g trustforge -m 0700 "$base/enrollment"
stat -c '%U:%G %a %n' "$base" "$base"/{state,artifacts,enrollment}
runuser -u trustforge -- test -w "$base/artifacts"
runuser -u trustforge -- test -w "$base/enrollment"

# Match the worker's initial job record. Do not edit failed jobs or active releases.
api=$(awk '$1=="server_name"{sub(/;$/,"",$2);print $2;exit}' /etc/nginx/sites-enabled/trustforge-api.conf)
oidc=$(awk '$1=="server_name"{sub(/;$/,"",$2);print $2;exit}' /etc/nginx/sites-enabled/trustforge-oidc.conf)
[[ $api =~ ^[a-zA-Z0-9.-]+$ && $oidc =~ ^[a-zA-Z0-9.-]+$ ]]
db -v api="$api" -v oidc="$oidc" <<'SQL'
BEGIN;
INSERT INTO certificate_jobs
 (id,service_id,requested_by,idempotency_key,created_at,state,version,attempt_count,execution_checkpoint)
SELECT gen_random_uuid(),s.id,'local-tls-recovery','recover-' || last_job.id,
       now(),'Queued',0,0,'{}'::jsonb
FROM managed_services s
JOIN deployment_versions v ON v.service_id=s.id AND v.status='Active'
CROSS JOIN LATERAL (
 SELECT j.id,j.state FROM certificate_jobs j
 WHERE j.service_id=s.id ORDER BY j.created_at DESC LIMIT 1
) last_job
WHERE s.host='127.0.0.1' AND s.reload_action_id='nginx-reload'
 AND (s.health_check_id,s.chain_path,to_jsonb(s.sans)) IN
 (('nginx-health-oidc','/etc/nginx/trustforge/oidc/current/chain.pem',jsonb_build_array(:'oidc'::text)),
  ('nginx-health-api','/etc/nginx/trustforge/api/current/chain.pem',jsonb_build_array(:'api'::text)))
 AND s.enabled AND s.renewal_enabled AND v.certificate_not_after <= now()
 AND last_job.state IN ('Failed','FailedRolledBack','RollbackFailed','Succeeded','Cancelled')
 AND NOT EXISTS (SELECT 1 FROM certificate_revocations r WHERE r.job_id=v.job_id)
ON CONFLICT DO NOTHING RETURNING service_id,id;
NOTIFY trustforge_job_submitted;
COMMIT;
SQL
status() {
    db -Atc "SELECT DISTINCT ON (s.id) s.health_check_id,j.state,left(j.failure_summary,230)
      FROM managed_services s JOIN certificate_jobs j ON j.service_id=s.id
      WHERE s.host='127.0.0.1' AND s.health_check_id IN ('nginx-health-oidc','nginx-health-api')
      ORDER BY s.id,j.created_at DESC"
}
for ((i=0;i<60;i++)); do
    rows=$(status)
    if ! grep -Eq '\|(Queued|Connecting|GeneratingCsr|CreatingOrder|AwaitingChallenge|Signing|Staging|Activating|Verifying)\|' <<<"$rows"; then break; fi
    sleep 3
done
echo "$rows"
nginx -t
systemctl reload nginx
for host in "$oidc" "$api"; do
    echo "$host"
    openssl s_client -connect 127.0.0.1:443 -servername "$host" </dev/null 2>/dev/null |
        openssl x509 -noout -subject -dates
done
check() { curl --noproxy '*' --cacert "$ca" --max-time 12 -fsS "$1" -o /dev/null -w 'HTTP %{http_code}\n'; }
check "https://$oidc/realms/trustforge-dev/.well-known/openid-configuration"
check "https://$api/health/ready"
