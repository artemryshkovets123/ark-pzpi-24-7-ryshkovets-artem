"""Live checks against the isolated Lab4 server and its PostgreSQL container."""
import subprocess
from uuid import uuid4, UUID
from client import Api, ApiError, Controller, DEMO_VERSION, SimulatedSensors

URL = 'http://127.0.0.1:5086'
CONTAINER = 'robostand-lab5-postgres-1'
count = 0


def check(condition, name):
    global count
    if not condition:
        raise AssertionError(name)
    count += 1
    print(f'PASS {count:02d}: {name}', flush=True)


def rejects(action, expected):
    try:
        action()
    except ApiError as error:
        return error.status == expected
    return False


def sql(query):
    result = subprocess.run(['docker', 'exec', '-i', CONTAINER, 'psql', '-U', 'robostand',
                             '-d', 'robostand', '-v', 'ON_ERROR_STOP=1', '-At'],
                            input=query, text=True, capture_output=True, check=True)
    return result.stdout.strip()


def user(role):
    api = Api(URL)
    email = f'lab5-{uuid4().hex}@example.test'
    password = 'Test!A1-' + uuid4().hex
    credentials = {'email': email, 'password': password}
    info = api.request('POST', '/api/auth/register', credentials)
    user_id = str(UUID(info['id']))
    if role != 'Developer':
        # Local test fixture only. Public registration cannot elevate roles.
        if role not in ('Operator', 'Administrator'):
            raise ValueError('Unexpected fixture role')
        sql(f'''UPDATE "Users" SET "RoleName"='{role}' WHERE "Id"='{user_id}';''')
    token = api.request('POST', '/api/auth/login', credentials)['token']
    return Api(URL, {'Authorization': 'Bearer ' + token}), user_id


def stand():
    id = str(uuid4())
    sql(f'''INSERT INTO "Stands" ("Id","Name","IsActive") VALUES ('{id}','Lab5 fixture {id}',true);''')
    return id


def device(admin, stand_id):
    info = admin.request('POST', '/api/admin/devices', {'standId': stand_id, 'name': 'Lab5 simulated sensor'})
    return Api(URL, {'X-Device-Id': info['id'], 'X-Device-Key': info['key']}), info['id']


def run(owner, owner_id, stand_id):
    reservation = str(uuid4())
    # Seed a currently active reservation without waiting for its future start.
    sql(f'''INSERT INTO "Reservations" ("Id","UserId","StandId","StartUtc","EndUtc","Status","CreatedAtUtc")
        VALUES ('{reservation}','{owner_id}','{stand_id}',now()-interval '1 minute',now()+interval '15 minutes','Active',now());''')
    item = owner.request('POST', '/api/runs', {'reservationId': reservation,
                         'exerciseVersionId': DEMO_VERSION, 'parameters': {}})
    return str(UUID(item['id']))


class RecordingApi:
    def __init__(self, api):
        self.api = api
        self.last_batch = None

    def request(self, method, path, data=None):
        if path.endswith('/telemetry'):
            self.last_batch = data
        return self.api.request(method, path, data)


def main():
    admin, _ = user('Administrator')
    operator, _ = user('Operator')
    owner, owner_id = user('Developer')
    first, second, third = stand(), stand(), stand()
    iot, device_id = device(admin, first)
    other, _ = device(admin, second)
    same_stand, _ = device(admin, first)
    stopped_device, _ = device(admin, third)
    id = run(owner, owner_id, first)
    base = '/api/iot/runs/' + id
    op = '/api/operator/runs/' + id
    check(rejects(lambda: Api(URL).request('GET', '/api/iot/tasks'), 401), 'Missing credentials rejected')
    check(iot.request('GET', '/api/iot/tasks') is None, 'Pending task hidden')
    check(rejects(lambda: iot.request('POST', base + '/start', {'zoneClear': True}), 409), 'Start without operator confirmation denied')
    operator.request('POST', op + '/confirm', {'zoneClear': True})
    task = iot.request('GET', '/api/iot/tasks')
    check(task['id'] == id, 'Confirmed task delivered to assigned stand')
    check(other.request('GET', '/api/iot/tasks') is None, 'Other stand cannot receive task')
    check(rejects(lambda: other.request('POST', base + '/start', {'zoneClear': True}), 404), 'Other stand start denied')
    check(rejects(lambda: iot.request('POST', base + '/start', {'zoneClear': False}), 409), 'Local interlock required')
    recording = RecordingApi(iot)
    c = Controller(recording, SimulatedSensors(), interval=0.05)
    check(c.execute(task, True) == 'Completed' and c.accepted == 4, 'Python device executes simulation and acknowledges four measurements')
    check(rejects(lambda: same_stand.request('GET', base + '/permission'), 404), 'Second device cannot take assigned run')
    check(rejects(lambda: iot.request('POST', base + '/start', {'zoneClear': True}), 409), 'Confirmation cannot be reused')
    result = iot.request('POST', base + '/telemetry', recording.last_batch)
    check(result == {'accepted': 0, 'duplicates': 2}, 'Identical batch replay deduplicated')
    stats = owner.request('GET', '/api/runs/' + id + '/statistics')
    check(stats['status'] == 'Completed' and stats['measurements'][0]['mean'] == 23
          and stats['measurements'][0]['count'] == 4, 'Stored statistics: four measurements, mean 23 C')
    stored = sql(f'''SELECT COUNT(*) FROM "TelemetryEvents" WHERE "ExerciseRunId"='{id}' AND "IoTDeviceId"='{device_id}';''')
    check(stored == '4', 'PostgreSQL stores device identity on each event')
    check(rejects(lambda: operator.request('POST', op + '/simulate-telemetry', recording.last_batch), 409), 'Operator simulation cannot alter device run')
    stopped_run = run(owner, owner_id, third)
    operator.request('POST', '/api/operator/runs/' + stopped_run + '/confirm', {'zoneClear': True})
    c2 = Controller(stopped_device, SimulatedSensors(limit_at=2), interval=0.05)
    check(c2.execute(stopped_device.request('GET', '/api/iot/tasks'), True) == 'Cancelled', 'Local limit switch stops simulation')
    admin.request('PUT', '/api/admin/devices/' + device_id + '/availability', {'isActive': False})
    check(rejects(lambda: iot.request('GET', '/api/iot/tasks'), 401), 'Revoked device rejected')
    print(f'LIVE INTEGRATION SUCCESS: {count}/{count}', flush=True)


if __name__ == '__main__':
    main()
