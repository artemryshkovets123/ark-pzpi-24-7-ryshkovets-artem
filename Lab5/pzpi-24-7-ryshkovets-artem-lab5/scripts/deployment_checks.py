"""Checks against the running, isolated Lab5 deployment; no physical hardware."""
import concurrent.futures
import json
import math
import subprocess
import sys
import threading
import time
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.request import urlopen
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'IoT'))
from integration_test import Api, user, stand, rejects, URL, CONTAINER, sql

passed = 0


def check(condition, title):
    global passed
    if not condition:
        raise AssertionError(title)
    passed += 1
    print(f'PASS {passed:02d}: {title}', flush=True)


def get(path):
    with urlopen(URL + path, timeout=20) as response:
        return response.status, response.read()


def stamp(value):
    return value.isoformat().replace('+00:00', 'Z')


def functional():
    code, body = get('/')
    check(code == 200 and b'RoboStand' in body and b'app.js' in body, 'Web page served by deployed API container')
    for asset in ('app.js', 'style.css'):
        code, body = get('/' + asset)
        check(code == 200 and body == (ROOT / 'RoboStand.Api/wwwroot' / asset).read_bytes(), f'{asset} served and matches source')
    check(Api(URL).request('GET', '/health/db')['status'] == 'ok', 'Database health')
    owner, owner_id = user('Developer')
    other, _ = user('Developer')
    admin, _ = user('Administrator')
    check(owner.request('GET', '/api/users/me')['id'] == owner_id, 'Login and own profile')
    check(rejects(lambda: owner.request('GET', '/api/admin/users'), 403), 'Developer cannot administer')
    admin.request('PUT', '/api/admin/users/' + owner_id + '/quota', {'dailyMinutes': 60})
    check(any(x['userId'] == owner_id and x['dailyMinutes'] == 60 for x in admin.request('GET', '/api/admin/configuration')['quotas']), 'Administrator quota update')
    sid = stand()
    check(any(s['id'] == sid for s in owner.request('GET', '/api/stands')), 'Stand catalog')
    start = (datetime.now(timezone.utc) + timedelta(days=2)).replace(hour=10, minute=0, second=0, microsecond=0)
    end = start + timedelta(minutes=60)
    payload = {'standId': sid, 'startUtc': stamp(start), 'endUtc': stamp(end)}
    r = owner.request('POST', '/api/reservations/', payload)
    check(r['status'] == 'Active', 'Reservation created')
    check(rejects(lambda: other.request('POST', '/api/reservations/', payload), 409), 'Conflicting reservation rejected')
    check(rejects(lambda: other.request('GET', '/api/reservations/' + r['id']), 404), 'Other user cannot read reservation')
    check(rejects(lambda: owner.request('POST', '/api/reservations/', {'standId': sid, 'startUtc': stamp(end), 'endUtc': stamp(end + timedelta(minutes=1))}), 409), 'Daily quota enforced')
    check(any(x['id'] == r['id'] for x in owner.request('GET', '/api/reservations/')), 'Own reservation listed')
    check(len(owner.request('GET', '/api/exercises')) > 0, 'Exercise catalog')
    owner.request('DELETE', '/api/reservations/' + r['id'])
    check(owner.request('GET', '/api/reservations/' + r['id'])['status'] == 'Cancelled', 'Reservation cancellation')
    print(f'DEPLOYMENT FUNCTIONAL SUCCESS: {passed}/{passed}', flush=True)


def docker_sql(database, query):
    return subprocess.run(['docker','exec','-i',CONTAINER,'psql','-X','-U','robostand','-d',database,'-v','ON_ERROR_STOP=1','-At'], input=query.encode(), capture_output=True, check=True).stdout.decode().strip()


def backup_restore():
    # Copy only to a unique, newly created temporary database, never overwrite primary data.
    db = 'restore_' + uuid4().hex
    marker = str(uuid4())
    docker_sql('robostand', f'''INSERT INTO "Stands" ("Id","Name","IsActive") VALUES ('{marker}','Restore test marker',true);''')
    created = False
    try:
        dump = subprocess.run(['docker','exec',CONTAINER,'pg_dump','-U','robostand','-d','robostand','--no-owner','--no-privileges'], capture_output=True, check=True).stdout
        docker_sql('postgres', 'CREATE DATABASE ' + db)
        created = True
        subprocess.run(['docker','exec','-i',CONTAINER,'psql','-X','-U','robostand','-d',db,'-v','ON_ERROR_STOP=1'], input=dump, capture_output=True, check=True)
        # Compare counts for stable tables and a known marker; background worker can change run status.
        tables = ['Users','Stands','Reservations','TelemetryEvents','ExerciseRuns','IoTDevices']
        counts = {}
        for table in tables:
            query = f'SELECT COUNT(*) FROM "{table}";'
            original, restored = docker_sql('robostand',query), docker_sql(db,query)
            if original != restored:
                raise AssertionError('Backup count differs for '+table)
            counts[table] = int(restored)
        if docker_sql(db,f'''SELECT COUNT(*) FROM "Stands" WHERE "Id"='{marker}';''') != '1':
            raise AssertionError('Restore marker absent')
        print(f'BACKUP RESTORE SUCCESS: {len(dump)} bytes; counts {json.dumps(counts)}; marker verified', flush=True)
    finally:
        if created:
            docker_sql('postgres','DROP DATABASE ' + db)
        docker_sql('robostand',f'''DELETE FROM "Stands" WHERE "Id"='{marker}';''')


def load():
    clients = 100
    barrier = threading.Barrier(clients)
    def request(index):
        barrier.wait(timeout=30)
        start = time.perf_counter()
        try:
            code, data = get('/api/stands' if index % 2 == 0 else '/api/exercises')
            ok = code == 200 and isinstance(json.loads(data),list)
        except Exception:
            ok = False
        return (time.perf_counter()-start)*1000,ok
    with concurrent.futures.ThreadPoolExecutor(max_workers=clients) as pool:
        results = list(pool.map(request,range(clients)))
    values = sorted(t for t,ok in results if ok)
    failed = clients-len(values)
    p95 = values[math.ceil(.95*len(values))-1] if values else None
    print('LOAD: 100 simultaneous clients, one request each; endpoints stands/exercises',flush=True)
    print(f'LOAD: success={len(values)}/{clients}; p95_ms={p95:.2f}' if p95 is not None else 'LOAD: no successful requests',flush=True)
    print('SC-4: '+('MET for measured workload' if failed==0 and p95 is not None and p95<=500 else 'NOT MET for measured workload'),flush=True)
    if failed:
        raise AssertionError('Load requests failed')


if __name__ == '__main__':
    functional()
    backup_restore()
    load()
