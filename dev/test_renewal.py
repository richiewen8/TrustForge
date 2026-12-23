"""Run the production queries in an isolated, disposable PostgreSQL 17 container."""
import subprocess
from pathlib import Path
from time import sleep

root = Path(__file__).resolve().parents[1]
query = (root / "TrustForge.Persistence/Renewal/PostgresRenewalCandidateStore.cs").read_text().split('"""')[1]
query = query.replace("@requested_by", "'renewal-scheduler'").replace("@now", "now()").replace("@minimum_interval", "interval '1 hour'")
rescue = (root / "deploy/bare-metal/recover-login-tls.sh").read_text().split("<<'SQL'\n")[1].split("\nSQL")[0]
rescue = "\\set api api.trustforge.internal\n\\set oidc id.trustforge.internal\n" + rescue
container = subprocess.check_output(["docker", "run", "--rm", "-d", "--network=none",
    "-e", "POSTGRES_HOST_AUTH_METHOD=trust", "postgres:17-alpine"], text=True).strip()

def sql(text):
    return subprocess.run(["docker","exec","-i",container,"psql","-XAtq","-U","postgres","-v","ON_ERROR_STOP=1"],
        input=text, text=True, stdout=subprocess.PIPE, check=True).stdout.strip()

try:
    for _ in range(60):
        if subprocess.run(["docker","exec",container,"pg_isready","-U","postgres","-h","127.0.0.1"],
                          stdout=subprocess.DEVNULL).returncode == 0:
            break
        sleep(.5)
    sql("""
    CREATE TABLE managed_services(id uuid DEFAULT gen_random_uuid(), name text, sans text[],
        enabled bool DEFAULT true, renewal_enabled bool DEFAULT true, renewal_lead_time interval DEFAULT '30 days');
    CREATE TABLE deployment_versions(service_id uuid, fingerprint text, certificate_not_after timestamptz,
        status text DEFAULT 'Active',job_id uuid DEFAULT gen_random_uuid());
    CREATE TABLE certificate_jobs(id uuid DEFAULT gen_random_uuid(), service_id uuid, requested_by text,
        idempotency_key text, created_at timestamptz, finished_at timestamptz, state text,
        version int,attempt_count int,execution_checkpoint jsonb, UNIQUE(service_id,requested_by,idempotency_key));
    CREATE TABLE certificate_revocations(job_id uuid);
    INSERT INTO managed_services(name,sans) VALUES ('nginx-api',ARRAY['api.trustforge.internal']);
    INSERT INTO deployment_versions SELECT id,'abc',now()+interval '31 days' FROM managed_services;
    """)
    assert not sql(query)
    sql("UPDATE deployment_versions SET certificate_not_after=now()+interval '30 days'")
    assert sql(query).endswith('|')
    sql("""INSERT INTO certificate_jobs(service_id,requested_by,idempotency_key,created_at,finished_at,state)
        SELECT id,'renewal-scheduler','renewal-abc',now()-interval '2 hours',now(),'Failed' FROM managed_services""")
    assert not sql(query)
    sql("UPDATE certificate_jobs SET finished_at=created_at")
    for state in ('Failed','FailedRolledBack','RollbackFailed'):
        sql(f"UPDATE certificate_jobs SET state='{state}'")
        assert sql(query).endswith(sql("SELECT id FROM certificate_jobs"))
    sql("UPDATE certificate_jobs SET state='Succeeded'")
    assert not sql(query)
    sql("""UPDATE certificate_jobs SET state='Failed';
        INSERT INTO certificate_jobs(service_id,requested_by,idempotency_key,created_at,finished_at,state)
        SELECT service_id,requested_by,'renewal-abc-retry-'||replace(id::text,'-',''),
               now()-interval '70 minutes',now()-interval '65 minutes','RollbackFailed' FROM certificate_jobs""")
    assert sql(query).endswith(sql("SELECT id FROM certificate_jobs ORDER BY created_at DESC LIMIT 1"))
    assert not sql(rescue)
    sql("UPDATE deployment_versions SET certificate_not_after=now()-interval '3 days'")
    assert sql(rescue)
    assert not sql(rescue) and not sql(query)
    print("Renewal window, cooldown, repeated failures, success, recovery and active job guards OK")
finally:
    subprocess.run(["docker","stop","-t","2",container],check=True)
