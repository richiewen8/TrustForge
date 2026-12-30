"""Offline tests: no privileges, network, or real service changes needed."""
import importlib.util
import base64
import hashlib
import http.server
import ssl
import socket
import subprocess
import threading
import json
import pathlib
import tempfile
import unittest
from unittest.mock import patch

Path = pathlib.Path
script = Path(__file__).resolve().parents[1] / "deploy/bare-metal/enroll-server.py"
spec = importlib.util.spec_from_file_location("enroll",script)
e = importlib.util.module_from_spec(spec)
spec.loader.exec_module(e)
probe_spec = importlib.util.spec_from_file_location("probe",script.with_name("https-check.py"))
probe = importlib.util.module_from_spec(probe_spec)
probe_spec.loader.exec_module(probe)
DOMAIN = "office.trustforge.internal"
BASE = "/etc/trustforge/tls/sample/current"


class Enrollment(unittest.TestCase):
    def test_setup_checks_before_changes(self):
        data=dict(mode="install", offlineFingerprint="SHA256:test", expected="10.1.2.3",
                  web="nginx", domain=DOMAIN, dns="10.1.2.1", zone="trustforge.internal",rootCa="test")
        with (patch.object(Path,"exists",return_value=False), patch.object(e,"active",return_value=False),
              patch.object(e.shutil,"which",return_value="/bin/tool"), patch.object(e,"run") as run,
              patch.object(e,"detect",return_value="nginx"), patch.object(e,"test_web"),
              patch.object(e,"sites"), patch.object(e,"plan"), patch.object(e,"configure_dns") as dns,
              patch.object(e,"install_ca") as ca, patch.object(e,"install") as install):
            key="256 SHA256:test root"
            ips=json.dumps([{"addr_info":[{"local":data["expected"]}]}])
            run.side_effect=["256 SHA256:other root",key,"[]",key,ips,key,ips]
            for change in ({},{},{"web":"apache2"}):
                with self.assertRaises(e.Problem):
                    e.enroll(dict(data,**change))
                for action in (dns,ca,install):
                    action.assert_not_called()
            self.assertEqual(e.enroll(data),"ok")
            for action in (dns,ca,install):
                action.assert_called_once()

    def test_ca_and_https(self):
        class Handler(http.server.BaseHTTPRequestHandler):
            def log_message(self,*args): pass
            def do_GET(self):
                self.send_response(200)
                self.end_headers()
                self.wfile.write(b'true' if self.path=="/healthcheck" else
                    b'{"installed":true,"maintenance":false,"needsDbUpgrade":false}')
        with tempfile.TemporaryDirectory() as d:
            cert,key=Path(d)/"test.pem",Path(d)/"key"
            subprocess.run(["openssl","req","-newkey","rsa:2048","-nodes","-x509","-days","1",
                "-subj","/CN="+DOMAIN,"-addext","subjectAltName=DNS:"+DOMAIN,
                "-addext","basicConstraints=critical,CA:TRUE","-keyout",key,"-out",cert],
                check=True,capture_output=True)
            pin=hashlib.sha256(ssl.PEM_cert_to_DER_cert(cert.read_text())).hexdigest().upper()
            with self.assertRaisesRegex(e.Problem,"指纹"):
                e.install_ca(dict(rootCa=cert.read_text(),caFingerprint="0"*64))
            with http.server.HTTPServer(("127.0.0.1",0), Handler) as server:
                tls=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
                tls.load_cert_chain(cert,key)
                server.socket=tls.wrap_socket(server.socket,server_side=True)
                thread=threading.Thread(target=server.serve_forever,daemon=True)
                thread.start()
                ctx=ssl.create_default_context(cafile=cert)
                connect=socket.create_connection
                lookup=socket.getaddrinfo
                try:
                    with patch.object(ssl,"create_default_context",return_value=ctx), \
                         patch.object(socket,"getaddrinfo",side_effect=lambda name,*args: lookup("127.0.0.1",*args)), \
                         patch.object(socket,"create_connection",side_effect=lambda *a,**kw:connect(server.server_address,timeout=3)):
                        for path in ("/healthcheck","/status.php"):
                            self.assertEqual(probe.check(DOMAIN,"127.0.0.1",path,pin),"OK 200")
                        self.assertIn("DNS",probe.check(DOMAIN,"10.0.0.1","/",pin))
                        self.assertIn("指纹",probe.check(DOMAIN,"127.0.0.1","/","0"*64))
                        with self.assertRaises(ssl.SSLCertVerificationError):
                            probe.check("wrong.internal","127.0.0.1","/",pin)
                finally:
                    server.shutdown()
                    thread.join(3)

    def test_sync_installs_once_and_keeps_original(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d)
            site=root/"site.conf"
            helper=root/"enroll-server.py"
            sid="b"*32
            original="server {\n  listen 80;\n  server_name "+DOMAIN+";\n}\n"
            site.write_text(original)
            base="/etc/trustforge/tls/"+sid+"/current/"
            cfg=dict(certificatePath=base+"certificate.pem",chainPath=base+"chain.pem",
                     privateKeyPath=base+"private-key.pem",reloadActionId="nginx-"+sid,
                     healthCheckId="tls-"+sid)
            enc=lambda s:base64.b64encode(s.encode()).decode()
            data=dict(web="nginx",id=sid,domain=DOMAIN,config=cfg,publicKey="fake",
                      installer=enc("test"),helper=enc("helper"),program=enc("program"))
            def mock_run(*args,**kwargs):
                if args[0]=="bash":
                    self.assertIn("--offline",args)
                    self.assertIn("activate "+sid,args[-1])
                    e.write(root/"actions.json",json.dumps({"other":["keep"]}))
            with patch.multiple(e,ETC=root,PROGRAM=str(helper)),patch.object(e,"detect",return_value="nginx"),patch.object(e,"sites",return_value={site:original}),patch.object(e,"run",side_effect=mock_run),patch.object(e.shutil,"which",return_value="ok"):
                e.install(data)
                e.install(data)
                self.assertEqual(site.read_text(),original)
                self.assertEqual(json.loads((root/"services"/(sid+".json")).read_text()),cfg)
                actions=json.loads((root/"actions.json").read_text())
                self.assertEqual(actions["other"],["keep"])
                self.assertEqual(actions["tls-"+sid][-1],DOMAIN)
                self.assertEqual(helper.read_text(),"program")

    def test_detect(self):
        for server in ("nginx","apache2"):
            with patch.object(e,"active",side_effect=lambda name: name==server):
                self.assertEqual(e.detect(),server)
        for value in (True,False):
            with patch.object(e,"active",return_value=value), self.assertRaises(e.Problem):
                e.detect()

    def test_nginx_sni(self):
        other = "server {\n listen 443 ssl;\n server_name other.internal;\n}\n"
        target = """server {
 listen 0.0.0.0:443 ssl http2;
 listen [::]:443 ssl default_server http2;
 server_name office.trustforge.internal;
 ssl_certificate /old/crt; # old
 ssl_certificate_key /old/key;
 location / { proxy_pass http://127.0.0.1; }
}"""
        _,modified = e.plan({"site":other+target},"nginx",DOMAIN,BASE)
        self.assertTrue(modified.startswith(other))
        self.assertIn("ssl_certificate "+BASE+"/chain.pem;",modified)
        self.assertIn("ssl_certificate_key "+BASE+"/private-key.pem;",modified)
        self.assertEqual(e.plan({"site":modified},"nginx",DOMAIN,BASE)[1],modified)
        for bad in (other,target+target,target.replace(DOMAIN,DOMAIN+" alias.example"),target.replace("ssl_certificate_key","include")):
            with self.assertRaises(e.Problem):
                e.plan({"one":bad},"nginx",DOMAIN,BASE)

    def test_apache_sni(self):
        http = "<VirtualHost *:80>\nServerName "+DOMAIN+"\n</VirtualHost>\n"
        target = """<VirtualHost *:443>
 ServerName office.trustforge.internal
 DocumentRoot /var/www/site
 SSLEngine on
 SSLCertificateFile /old/fullchain.pem
 SSLCertificateKeyFile /old/privkey.pem
</VirtualHost>"""
        _,modified=e.plan({"a":http+target},"apache2",DOMAIN,BASE)
        self.assertIn("SSLCertificateFile "+BASE+"/chain.pem",modified)
        self.assertIn("SSLCertificateKeyFile "+BASE+"/private-key.pem",modified)
        self.assertTrue(modified.startswith(http))
        self.assertIn("*:80 *:443",e.plan({"a":http},"apache2",DOMAIN,BASE)[1])
        self.assertIn("listen 443 ssl;",e.plan({"a":"server {\n server_name "+DOMAIN+";\n}"},"nginx",DOMAIN,BASE)[1])

    def test_restore_on_bad_config(self):
        with tempfile.TemporaryDirectory() as d, patch.object(e,"ETC",Path(d)):
            state=Path(d)/"web/id"
            state.mkdir(parents=True)
            path=Path(d)/"site"
            link=Path(d)/"current"
            link.symlink_to(state)
            e.write(path,"before")
            e.write(state/"site.json",json.dumps(dict(path=str(path),current=str(link),web="apache2")))
            e.write(state/"original","before")
            e.write(state/"managed","after")
            with patch.object(e,"run"),patch.object(e,"test_web",side_effect=[e.Problem("failure"),None]), self.assertRaises(e.Problem):
                e.switch("id")
            self.assertEqual(path.read_text(),"before")
            with patch.object(e,"run"):
                e.switch("id")
                self.assertEqual(path.read_text(),"after")
                link.unlink()
                e.switch("id")
                self.assertEqual(path.read_text(),"before")

    def test_dns(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d)
            stub=root/"stub-resolv.conf"
            stub.touch()
            link=root/"client"
            link.symlink_to(stub)
            drop=root/"90-trustforge-trustforge.internal.conf"
            def invoke(*args,**kwargs):
                return {"resolvectl dns":"Global: 10.0.0.11", "getent ahostsv4 "+DOMAIN:"10.0.0.12 STREAM test"}.get(" ".join(args),"")
            with patch.multiple(e,STUB=stub,RESOLV=link,RESOLVED=root,ETC=root),patch.object(e,"active",return_value=True),patch.object(e,"run",side_effect=invoke),patch.object(e.time,"sleep"):
                e.configure_dns("10.0.0.11","trustforge.internal",DOMAIN,"10.0.0.12")
                cfg=drop.read_text()
                self.assertIn("Domains=~trustforge.internal",cfg)
                self.assertIn("DNS=10.0.0.11",cfg)
                with self.assertRaises(e.Problem):
                    e.configure_dns("10.0.0.15","trustforge.internal",DOMAIN,"10.0.0.12")
                self.assertEqual(drop.read_text(),cfg)
                with self.assertRaises(e.Problem):
                    e.configure_dns("10.0.0.11","trustforge.internal",DOMAIN,"10.0.0.99")
                with self.assertRaises(e.Problem):
                    e.configure_dns("10.0.0.11","../invalid",DOMAIN,"10.0.0.12")


if __name__ == "__main__":
    unittest.main()
