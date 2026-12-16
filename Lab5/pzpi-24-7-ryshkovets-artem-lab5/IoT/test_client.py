import unittest
from datetime import datetime, timedelta, timezone
from urllib.error import URLError
from uuid import uuid4

from client import Api, Controller, DEMO_VERSION, SimulatedSensors


class FakeApi:
    def __init__(self, revoked=False, lose_response=False):
        self.revoked = revoked
        self.lose_response = lose_response
        self.events = {}
        self.started = 0
        self.finished = None
        self.batches = []

    def request(self, method, path, data=None):
        if path.endswith('/start'):
            self.started += 1
            return {'status': 'Running'}
        if path.endswith('/permission'):
            return {'allowed': not self.revoked}
        if path.endswith('/telemetry'):
            accepted = 0
            self.batches.append([event['id'] for event in data['events']])
            for event in data['events']:
                if event['id'] not in self.events:
                    accepted += 1
                    self.events[event['id']] = event
            if self.lose_response:
                self.lose_response = False
                raise URLError('simulated lost response')
            return {'accepted': accepted, 'duplicates': len(data['events']) - accepted}
        if path.endswith('/finish'):
            self.finished = 'Cancelled' if data['stopped'] else 'Completed'
            return {'status': self.finished}
        raise AssertionError(path)


def task():
    return {'id': str(uuid4()), 'exerciseVersionId': DEMO_VERSION, 'parameters': {},
            'mode': 'simulation', 'endUtc': (datetime.now(timezone.utc) + timedelta(minutes=1)).isoformat()}


class ClientTests(unittest.TestCase):
    def test_complete(self):
        api = FakeApi()
        c = Controller(api, SimulatedSensors(), interval=0)
        self.assertEqual('Completed', c.execute(task(), True))
        self.assertEqual(4, len(api.events))
        self.assertEqual(4, c.accepted)

    def test_confirmation_required(self):
        api = FakeApi()
        self.assertEqual('Rejected', Controller(api, SimulatedSensors()).execute(task()))
        self.assertEqual(0, api.started)

    def test_unknown_version(self):
        api = FakeApi()
        item = task()
        item['exerciseVersionId'] = str(uuid4())
        self.assertEqual('Rejected', Controller(api, SimulatedSensors()).execute(item, True))
        self.assertEqual(0, api.started)

    def test_limit_switch(self):
        api = FakeApi()
        sensors = SimulatedSensors(limit_at=1)
        self.assertEqual('Cancelled', Controller(api, sensors, interval=0).execute(task(), True))
        self.assertTrue(sensors.stopped)

    def test_revoked_permission(self):
        api = FakeApi(revoked=True)
        self.assertEqual('Cancelled', Controller(api, SimulatedSensors(), interval=0).execute(task(), True))
        self.assertEqual({}, api.events)

    def test_lost_response_retries_same_ids(self):
        api = FakeApi(lose_response=True)
        self.assertEqual('Completed', Controller(api, SimulatedSensors(), interval=0).execute(task(), True))
        self.assertEqual(api.batches[0], api.batches[1])
        self.assertEqual(4, len(api.events))

    def test_http_remote_rejected(self):
        with self.assertRaises(ValueError):
            Api('http://example.test')

    def test_expired_task(self):
        api = FakeApi()
        item = task()
        item['endUtc'] = (datetime.now(timezone.utc) - timedelta(seconds=1)).isoformat()
        self.assertEqual('Rejected', Controller(api, SimulatedSensors()).execute(item, True))
        self.assertEqual(0, api.started)


if __name__ == '__main__':
    unittest.main()
