"""Loopback-only TLS test of the SMTP transport embedded in the API."""
from pathlib import Path
import json, os, socket, ssl, subprocess, sys, tempfile, threading

script=Path("TrustForge.Api/AdminMail.cs").read_text(encoding="utf-8-sig").split('const string Script="""')[1].split('"""')[0]
with tempfile.TemporaryDirectory() as folder:
    cert=folder+'/test.pem'
    key=folder+'/test.key'
    subprocess.run(['openssl','req','-x509','-newkey','rsa:2048','-nodes','-days','1','-keyout',key,'-out',cert,
                    '-subj','/CN=localhost','-addext','subjectAltName=DNS:localhost'],check=True,stderr=subprocess.DEVNULL)
    tls=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.load_cert_chain(cert,key)
    for port in [465,587]:
        with socket.socket() as listener:
            listener.bind(('127.0.0.1',0))
            listener.listen()
            received=[]
            def serve():
                conn,_=listener.accept()
                conn.settimeout(6)
                if port==465: conn=tls.wrap_socket(conn,server_side=True)
                conn.sendall(b'220 localhost\r\n')
                while True:
                    line=conn.makefile('rb',buffering=0).readline()
                    if not line: break
                    cmd=line.split()[0].upper()
                    if cmd==b'EHLO': reply=b'250-localhost\r\n250-STARTTLS\r\n250 AUTH PLAIN'
                    elif cmd==b'STARTTLS':
                        conn.sendall(b'220 ready\r\n')
                        conn=tls.wrap_socket(conn,server_side=True)
                        continue
                    elif cmd==b'AUTH':
                        assert isinstance(conn,ssl.SSLSocket)
                        reply=b'235 authenticated'
                    elif cmd==b'DATA':
                        conn.sendall(b'354 proceed\r\n')
                        msg=b''
                        while not msg.endswith(b'\r\n.\r\n'): msg+=conn.recv(8192)
                        received.append(msg)
                        reply=b'250 OK'
                    elif cmd==b'QUIT':
                        conn.sendall(b'221 bye\r\n')
                        conn.close()
                        break
                    else: reply=b'250 OK'
                    conn.sendall(reply+b'\r\n')
            thread=threading.Thread(target=serve,daemon=True)
            thread.start()
            payload=dict(Host='localhost',Port=port,Sender='sender@corp.test',Recipients='ops@corp.test,it@corp.test',
                         Username='sender',password='fixture-secret',subject='测试告警',body='测试')
            code=script.replace("args=(c['Host'],c['Port'])",f"args=('localhost',{listener.getsockname()[1]})")
            subprocess.run([sys.executable,'-I','-c',code],input=json.dumps(payload).encode(),check=True,
                           env=dict(os.environ,SSL_CERT_FILE=cert),timeout=12)
            thread.join(2)
            assert len(received)==1 and b'fixture-secret' not in received[0] and b'ops@corp.test' not in received[0]
            print('SMTP TLS OK',port)
