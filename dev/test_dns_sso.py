"""Offline regression checks for native DNS provisioning and OIDC redirects."""
import runpy
import unittest
from unittest.mock import patch
from urllib.error import HTTPError
from urllib.parse import urlencode

ns = runpy.run_path('deploy/bare-metal/connect-dns-sso.py')
origin = 'https://dns.corp.internal'
issuer = 'https://id.corp.internal/realms/trustforge-dev'
client = dict(clientId='tf-technitium', redirectUris=[origin+'/sso/callback'])


class NativeDNS(unittest.TestCase):
    def check_redirect(self, **values):
        query = urlencode(dict(client_id='tf-technitium', **values))
        location = issuer + '/protocol/openid-connect/auth?' + query
        redirect = HTTPError(origin, 302, '', {'Location': location}, None)
        with patch.object(ns['opener'], 'open', side_effect=redirect), patch('time.sleep'):
            ns['verify'](origin, issuer, client)

    def test_redirects(self):
        self.check_redirect(redirect_uri=client['redirectUris'][0])
        self.check_redirect(request_uri='urn:ietf:params:oauth:request_uri:test')
        with self.assertRaises(SystemExit):
            self.check_redirect(redirect_uri='https://other.invalid/')
        with self.assertRaises(SystemExit):
            self.check_redirect(request_uri='https://other.invalid/')

    def test_preserve_groups(self):
        fn = ns['grant_view']
        old = dict(name='Custom', canView=True, canModify=True, canDelete=False)
        acl = [old]
        def post(path, token, **fields):
            if path.endswith('/get'):
                return dict(groupPermissions=list(acl))
            self.assertEqual(fields,dict(section='Zones',
                groupPermissions='Custom|true|true|false|TF-DNS-Readers|true|false|false'))
            acl.append(dict(name=ns['GROUP'],canView=True,canModify=False,canDelete=False))
        with patch.dict(fn.__globals__, post=post):
            for _ in range(2):
                fn('session', 'admin/permissions', section='Zones')
            self.assertEqual(len(acl), 2)
            acl[-1]['canModify'] = True
            with self.assertRaises(SystemExit):
                fn('session', 'admin/permissions', section='Zones')

    def test_management_network(self):
        interfaces = b'[{"addr_info":[{"local":"10.0.0.11","prefixlen":24}]}]'
        with patch('subprocess.check_output', return_value=interfaces), patch.dict('os.environ',clear=True):
            self.assertEqual(ns['subnet']('10.0.0.11'), '10.0.0.0/24 10.0.0.11')
            with patch.dict('os.environ',TF_DNS_ADMIN_CIDR='0.0.0.0/0'), self.assertRaises(SystemExit):
                ns['subnet']('10.0.0.11')


if __name__ == '__main__':
    unittest.main()
