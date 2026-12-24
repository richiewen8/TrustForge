"""Offline recovery policy tests. Does not require root or touch host services."""
import json
from pathlib import Path
import runpy
import tempfile
import unittest
from unittest.mock import Mock, patch

dr = runpy.run_path(str(Path(__file__).resolve().parents[1]/'deploy/bare-metal/trustforge-dr.py'))
peer = ('corp.internal','10.0.0.14','transfer')


class Recovery(unittest.TestCase):
    def test_address(self):
        dr['validate_peer'](*peer)
        for value in ('127.0.0.1','203.0.113.1','-f','localhost'):
            with self.assertRaises(ValueError if value in ('localhost','-f') else RuntimeError):
                dr['validate_peer'](peer[0],value,peer[2])

    def test_acl(self):
        opt = dict(type='Primary', availableTsigKeyNames=['transfer'],
                   notify='ZoneNameServers',zoneTransfer='AllowOnlyZoneNameServers')
        api = Mock(side_effect=[dict(token='t'),{},opt,{}, {}, {}])
        with patch.object(Path, 'read_text', return_value='fixture'), patch.dict(dr['sync'].__globals__, api=api):
            dr['sync'](*peer)
            self.assertEqual(api.call_args_list[3].kwargs['zoneTransferTsigKeyNames'],'transfer')
            self.assertEqual(api.call_args_list[4].kwargs['zoneTransferNetworkACL'],peer[1])
            self.assertEqual(api.call_args_list[-1].args[0],'user/logout')
            for override in [dict(zoneTransfer='Allow'),dict(availableTsigKeyNames=[]),
                             dict(notify='SpecifiedNameServers'),dict(type='Secondary')]:
                api.side_effect=[dict(token='t'),{},dict(opt,**override),{}]
                with self.assertRaises(RuntimeError):
                    dr['sync'](*peer)

    def test_soa(self):
        answer = ';; flags: qr aa; QUERY: 1\ncorp.internal. 300 IN SOA ns. contact. 42 1 2 3 4'
        with patch.dict(dr['serial'].__globals__, out=Mock(side_effect=[answer,answer.replace(' aa','')])):
            self.assertEqual(dr['serial']('127.0.0.1',peer[0]),42)
            with self.assertRaises(RuntimeError):
                dr['serial']('127.0.0.1',peer[0])

    def test_existing_primary_preserved(self):
        api = Mock(side_effect=[dict(token='t'),dict(zones=[dict(name=peer[0],type='Primary')]),{}])
        with patch('getpass.getpass',return_value='fixture'), patch.dict(dr['secondary'].__globals__,api=api):
            with self.assertRaises(RuntimeError):
                dr['secondary'](*peer)
            self.assertEqual(api.call_count,3)

    def test_schedule(self):
        import datetime
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            status = root/'status.json'
            backup = Mock(return_value={'snapshot':'12345678'})
            with patch.dict(dr['worker'].__globals__, QUEUE=root, STATE=status, PEER=root/'peer',
                            repo=Mock(return_value=[]), backup=backup), patch('shutil.chown'):
                (root/f'daily-{datetime.datetime.now().hour:02}').touch()
                dr['worker']()
                dr['worker']()
                dr['worker']()
                backup.assert_called_once()
                (root/'disable').touch()
                dr['worker']()
                self.assertNotIn('hour',json.loads(status.read_text()))


if __name__ == '__main__':
    unittest.main()
