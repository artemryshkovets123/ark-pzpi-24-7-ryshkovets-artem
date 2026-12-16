"""Local simulation client. No GPIO, motors, or camera are accessed."""
import argparse
import json
import os
import sys
import time
import uuid
from collections import deque
from datetime import datetime, timezone
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener

DEMO_VERSION = '30000000-0000-0000-0000-000000000001'


class ApiError(Exception):
    def __init__(self, status):
        super().__init__(f'HTTP {status}')
        self.status = status


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class Api:
    def __init__(self, url, headers=None, timeout=3):
        parts = urlsplit(url)
        if (parts.scheme != 'https' and not
                (parts.scheme == 'http' and parts.hostname in ('localhost', '127.0.0.1', '::1'))):
            raise ValueError('HTTPS required except for local simulation')
        if not parts.hostname or parts.username or parts.password or parts.query or parts.fragment:
            raise ValueError('Invalid API URL')
        self.url = url.rstrip('/')
        self.headers = headers or {}
        self.timeout = timeout
        self.opener = build_opener(NoRedirect())

    def request(self, method, path, data=None):
        body = None if data is None else json.dumps(data).encode('utf-8')
        request = Request(self.url + path, data=body, method=method,
                          headers={'Content-Type': 'application/json', **self.headers})
        try:
            with self.opener.open(request, timeout=self.timeout) as response:
                raw = response.read(1024 * 1024 + 1)
                if len(raw) > 1024 * 1024:
                    raise ValueError('Response too large')
                return json.loads(raw) if raw else None
        except HTTPError as error:
            raise ApiError(error.code) from None


def utc_now():
    return datetime.now(timezone.utc).isoformat(timespec='microseconds').replace('+00:00', 'Z')


def deadline(value):
    return datetime.fromisoformat(value.replace('Z', '+00:00'))


class SimulatedSensors:
    def __init__(self, pause_file=None, limit_at=None):
        self.pause_file = Path(pause_file) if pause_file else None
        self.limit_at = limit_at
        self.index = 0
        self.stopped = False

    def zone_clear(self):
        return not self.stopped and not (self.pause_file and self.pause_file.exists()) and (
            self.limit_at is None or self.index < self.limit_at)

    def sample(self):
        if not self.zone_clear():
            raise RuntimeError('Local interlock')
        value = 20 + self.index * 2
        self.index += 1
        return value

    def stop(self):
        self.stopped = True


class Controller:
    def __init__(self, api, sensors, batch_size=2, sample_count=4, interval=0.25):
        if not 1 <= batch_size <= 100 or not 1 <= sample_count <= 100 or not 0 <= interval <= 1:
            raise ValueError('Invalid local configuration')
        self.api = api
        self.sensors = sensors
        self.batch_size = batch_size
        self.sample_count = sample_count
        self.interval = interval
        self.queue = deque()
        self.capacity = 100
        self.accepted = 0

    def flush(self, path, end):
        if not self.queue:
            return
        batch = {'events': list(self.queue)}
        # Retrying the same IDs preserves idempotence after a lost response.
        for attempt in range(2):
            if not self.sensors.zone_clear() or datetime.now(timezone.utc) >= end:
                raise RuntimeError('Local permission expired')
            try:
                result = self.api.request('POST', path + '/telemetry', batch)
                if result['accepted'] + result['duplicates'] != len(self.queue):
                    raise RuntimeError('Incomplete batch acknowledgement')
                self.accepted += result['accepted'] + result['duplicates']
                self.queue.clear()
                return
            except (URLError, TimeoutError, OSError):
                if attempt:
                    raise

    def execute(self, task, local_confirmation=False):
        if (not local_confirmation or task.get('mode') != 'simulation'
                or task.get('exerciseVersionId') != DEMO_VERSION or task.get('parameters') != {}):
            return 'Rejected'
        if not self.sensors.zone_clear() or datetime.now(timezone.utc) >= deadline(task['endUtc']):
            return 'Rejected'
        run_id = str(uuid.UUID(task['id']))
        path = '/api/iot/runs/' + run_id
        started = False
        try:
            end = deadline(task['endUtc'])
            started = True
            self.api.request('POST', path + '/start', {'zoneClear': True})
            for sequence in range(self.sample_count):
                if not self.sensors.zone_clear() or datetime.now(timezone.utc) >= end:
                    raise RuntimeError('Local stop')
                permission = self.api.request('GET', path + '/permission')
                if not permission['allowed'] or not self.sensors.zone_clear():
                    raise RuntimeError('Permission revoked')
                if len(self.queue) >= self.capacity:
                    raise RuntimeError('Queue capacity exceeded')
                self.queue.append({'id': str(uuid.uuid4()), 'sequenceNumber': sequence,
                                   'capturedAtUtc': utc_now(), 'metric': 'temperature',
                                   'value': self.sensors.sample(), 'unit': 'C'})
                if len(self.queue) >= self.batch_size:
                    self.flush(path, end)
                time.sleep(self.interval)
            self.flush(path, end)
            if not self.sensors.zone_clear() or datetime.now(timezone.utc) >= end:
                raise RuntimeError('Local stop')
            self.sensors.stop()
            return self.api.request('POST', path + '/finish', {'success': True, 'stopped': False})['status']
        except (ApiError, URLError, TimeoutError, OSError, RuntimeError, ValueError, KeyError):
            self.sensors.stop()
            self.queue.clear()
            if started:
                try:
                    return self.api.request('POST', path + '/finish', {'success': False, 'stopped': True})['status']
                except (ApiError, URLError, TimeoutError, OSError, ValueError, KeyError):
                    pass
            return 'StoppedLocally'
        finally:
            self.sensors.stop()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--url', default='http://127.0.0.1:5085')
    parser.add_argument('--pause-file', default='pause.flag')
    parser.add_argument('--confirm-simulated-zone', action='store_true')
    args = parser.parse_args()
    device = os.environ.get('ROBOSTAND_DEVICE_ID')
    key = os.environ.get('ROBOSTAND_DEVICE_KEY')
    if not device or not key:
        parser.error('Set ROBOSTAND_DEVICE_ID and ROBOSTAND_DEVICE_KEY in the local environment')
    api = Api(args.url, {'X-Device-Id': str(uuid.UUID(device)), 'X-Device-Key': key})
    task = api.request('GET', '/api/iot/tasks')
    if task is None:
        print('No confirmed task')
        return 0
    controller = Controller(api, SimulatedSensors(args.pause_file))
    status = controller.execute(task, args.confirm_simulated_zone)
    print(f'Simulation result: {status}; acknowledged measurements: {controller.accepted}')
    return 0 if status == 'Completed' else 1


if __name__ == '__main__':
    sys.exit(main())
