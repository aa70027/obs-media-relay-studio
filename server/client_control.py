"""Authenticated Windows policy and demand-driven, bounded camera snapshot transport."""
import base64
import copy
import hmac
import json
from pathlib import Path
import re
import sqlite3
import threading
import time
from urllib.parse import parse_qs, urlsplit
import uuid

SCHEMA = json.loads((Path(__file__).parent / 'client-settings-schema.json').read_text(encoding='utf-8'))
ID = re.compile(r'[a-f0-9]{32}')
IMAGE_LIMIT = 30 * 1024


def identifier(value):
    if not isinstance(value, str) or not ID.fullmatch(value):
        raise ValueError('Invalid identifier')
    return value


def text(value, limit, required=False):
    if not isinstance(value, str) or len(value) > limit or any(ord(c) < 32 for c in value) or required and not value.strip():
        raise ValueError('Invalid text value')
    return value


def camera_list(items):
    if not isinstance(items, list) or len(items) > 16:
        raise ValueError('At most 16 cameras are supported')
    result, seen = [], set()
    for item in items:
        key = identifier(item.get('Id'))
        if key in seen:
            raise ValueError('Duplicate camera')
        seen.add(key)
        camera = {'Id': key, 'Name': text(item.get('Name'), 80, True), 'Enabled': item.get('Enabled') is True}
        for field in ('Url', 'OriginalUrl'):
            value = text(item.get(field, ''), 2048, field == 'Url')
            link = urlsplit(value)
            if value and (link.scheme not in ('http', 'https') or not link.hostname or link.username or link.password):
                raise ValueError('Camera URL must be HTTP/HTTPS; use the separate credential fields')
            camera[field] = value
        for field in ('Username', 'Password'):
            camera[field] = text(item.get(field, ''), 1024)
        result.append(camera)
    return result


def validate_settings(values):
    if not isinstance(values, dict) or set(values) != set(SCHEMA):
        raise ValueError('The complete client settings are required; connection fields are not remotely configurable')
    result = copy.deepcopy(values)
    for name, spec in SCHEMA.items():
        value, kind = result[name], spec['type']
        if kind == 'boolean' and type(value) is not bool:
            raise ValueError('Invalid boolean: ' + name)
        if kind == 'integer' and (type(value) is not int or not spec['min'] <= value <= spec['max']):
            raise ValueError('Out of range: ' + name)
        if kind == 'select' and (type(value) is not type(spec['default']) or value not in spec['options']):
            raise ValueError('Invalid selection: ' + name)
        if kind in ('string', 'password'):
            text(value, spec['maxLength'])
    if result['AudioResumeVideoQueue'] >= result['AudioPauseVideoQueue']:
        raise ValueError('Resume queue must be smaller than pause queue')
    if result['ManageReceiver'] and not re.fullmatch(r'[A-Za-z0-9_-]+', result['ObsPath']):
        raise ValueError('Invalid OBS path')
    if result['ObsControl'] and not result['ObsHost'].strip():
        raise ValueError('OBS host is required')
    if not result['ManageReceiver']:
        link = urlsplit(result['IngestUrl'])
        if link.scheme not in ('rtmp', 'rtsp', 'srt') or not link.hostname:
            raise ValueError('Invalid ingest URL')
    sources = result['VideoSources']
    if not isinstance(sources, dict) or not isinstance(sources.get('Items'), list) or len(sources['Items']) > 24:
        raise ValueError('Invalid video source list')
    seen, devices, obs_count = set(), set(), 0
    for item in sources['Items']:
        key = identifier(item.get('Id'))
        if key in seen:
            raise ValueError('Duplicate video source')
        seen.add(key)
        text(item.get('Name'), 80, True)
        address = text(item.get('Address'), 2048)
        kind = item.get('Kind')
        if type(item.get('Enabled')) is not bool or type(item.get('Preview')) is not bool:
            raise ValueError('Invalid video source flags')
        if kind == 'obs':
            obs_count += 1
        elif kind == 'network':
            link = urlsplit(address)
            if link.scheme not in ('rtmp', 'rtmps', 'rtsp', 'rtsps') or not link.hostname:
                raise ValueError('Invalid video source URL')
        elif kind == 'device':
            if not address or ':audio=' in address or address.lower() in devices:
                raise ValueError('Invalid or duplicate capture device')
            devices.add(address.lower())
        elif kind != 'screen' or not address:
            raise ValueError('Invalid video source type')
    active = [item['Id'] for item in sources['Items'] if item['Enabled']]
    if result['Video'] and not active or obs_count > 1 or (sources.get('Selected') not in active if active else sources.get('Selected') != ''):
        raise ValueError('Select an enabled video source')
    result['Cameras'] = camera_list(result['Cameras'])
    return result


class ClientControl:
    def __init__(self, origin):
        self.origin = origin
        self.condition = threading.Condition()
        self.pending, self.images = {}, {}
        self.preview_pending, self.preview_images = {}, {}
        seed = origin.root / 'camera-defaults.json'
        if seed.exists() and origin.get('camera_defaults', None) is None:
            try:
                origin.set('camera_defaults', camera_list(json.loads(seed.read_text(encoding='utf-8'))))
            except (OSError, ValueError, TypeError, AttributeError):
                pass

    def policy(self):
        return self.origin.get('client_policy', {'mode': 'client', 'revision': 0, 'settings': None})

    def registry(self):
        return self.origin.get('windows_clients', {})

    def interval(self):
        return self.origin.get('camera_interval', 5)

    def admin(self):
        clients = self.registry()
        for client in clients.values(): client['connected'] = time.time() - client.get('seen', 0) < 20
        current = self.origin.get('heartbeat', {}).get('client_id', '')
        return {'policy': self.policy(), 'clients': clients, 'current_client': current, 'schema': SCHEMA,
                'camera_interval_seconds': self.interval(), 'recording_source': self.origin.get('recording_source', 'legacy')}

    def configure(self, values):
        action = values.get('action')
        with self.condition:
            if action == 'apply':
                mode = values.get('mode')
                if mode not in ('client', 'server'):
                    raise ValueError('Invalid settings source')
                old = self.policy()
                settings = validate_settings(values.get('settings')) if mode == 'server' else old.get('settings')
                self.origin.set('client_policy', {'mode': mode, 'settings': settings, 'revision': old['revision'] + 1})
            elif action == 'read':
                key = identifier(values.get('client_id'))
                clients = self.registry()
                if key not in clients:
                    raise ValueError('Windows client is not registered')
                clients[key]['read_request'] = uuid.uuid4().hex
                self.origin.set('windows_clients', clients)
            elif action == 'media':
                interval, source = values.get('camera_interval_seconds'), values.get('recording_source')
                if type(interval) is not int or not 2 <= interval <= 300 or source not in ('studio', 'legacy'):
                    raise ValueError('Invalid media settings')
                self.origin.set('camera_interval', interval)
                self.origin.set('recording_source', source)
                target = self.origin.root / 'recording-source'
                pending = target.with_suffix('.new')
                pending.write_text(source + '\n')
                pending.replace(target)
            else:
                raise ValueError('Invalid client settings action')
        return self.admin()

    def agent(self, values):
        key = identifier(values.get('client_id'))
        cameras = camera_list(values.get('cameras', []))
        preview_key = text(values.get('input_preview_key', ''), 64)
        if preview_key and not re.fullmatch(r'[a-f0-9]{64}', preview_key): raise ValueError('Invalid input preview key')
        with self.condition:
            clients = self.registry()
            item = clients.get(key, {})
            if item.get('input_preview_key') != preview_key:
                self.preview_images = {k: v for k, v in self.preview_images.items() if k[0] != key}
                self.preview_pending = {k: v for k, v in self.preview_pending.items() if v['client'] != key}
            item.update({'version': text(values.get('version', ''), 32), 'seen': int(time.time()), 'cameras': cameras,
                         'input_preview_key': preview_key, 'input_preview_supported': values.get('input_preview_supported') is True,
                         'applied_revision': int(values.get('applied_revision', 0)), 'error': text(values.get('error', ''), 1000)})
            if values.get('settings') is not None:
                item['settings'] = validate_settings(values['settings'])
                if values.get('read_request') == item.get('read_request'):
                    item.pop('read_request', None)
                item['settings_received'] = time.time()
            clients[key] = item
            if len(clients) > 64:
                clients = dict(sorted(clients.items(), key=lambda pair: pair[1]['seen'], reverse=True)[:64])
            self.origin.set('windows_clients', clients)
            self.condition.notify_all()
            now = time.time()
            self.pending = {request: data for request, data in self.pending.items() if now - data['created'] < 15}
            self.preview_pending = {r: d for r, d in self.preview_pending.items() if now - d['created'] < 15}
            preview_requests = [{'id': r, 'source_key': d['source']} for r, d in self.preview_pending.items() if d['client'] == key]
            requests = [{'id': request, 'camera_id': data['camera']} for request, data in self.pending.items() if data['client'] == key]
            policy = copy.deepcopy(self.policy())
            if policy['mode'] != 'server' or policy['revision'] == item['applied_revision']:
                policy['settings'] = None
            return {'policy': policy, 'read_request': item.get('read_request'), 'camera_requests': requests,
                    'input_preview_requests': preview_requests,
                    'camera_defaults': None if values.get('camera_initialized') else self.origin.get('camera_defaults', []),
                    'camera_interval_seconds': self.interval()}

    def inventory(self):
        clients = self.registry()
        current = self.origin.get('heartbeat', {}).get('client_id')
        if current not in clients and clients:
            current = max(clients, key=lambda key: clients[key]['seen'])
        item = clients.get(current, {})
        cameras = item.get('cameras', [])
        if not clients:
            policy = self.policy()
            cameras = policy['settings']['Cameras'] if policy['mode'] == 'server' and policy.get('settings') else self.origin.get('camera_defaults', [])
        return {'client_id': current or '', 'connected': time.time() - item.get('seen', 0) < 20, 'supported': bool(clients),
                'cameras': [{'id': c['Id'], 'name': c['Name']} for c in cameras if c['Enabled']]}

    def original(self, camera):
        inventory = self.inventory()
        clients = self.registry()
        cameras = clients.get(inventory['client_id'], {}).get('cameras', [])
        if not clients:
            policy = self.policy()
            cameras = policy['settings']['Cameras'] if policy['mode'] == 'server' and policy.get('settings') else self.origin.get('camera_defaults', [])
        return next((c for c in cameras if c['Id'] == camera and c['Enabled']), None)

    def image(self, camera):
        identifier(camera)
        inventory = self.inventory()
        if not inventory['connected'] or not any(c['id'] == camera for c in inventory['cameras']):
            return None
        key = (inventory['client_id'], camera)
        with self.condition:
            cached = self.images.get(key)
            if cached and time.time() - cached['received'] < self.interval():
                return cached['data']
            request = next((r for r, d in self.pending.items() if (d['client'], d['camera']) == key and time.time() - d['created'] < 12), None)
            if request is None:
                if len(self.pending) >= 64:
                    return None
                request = uuid.uuid4().hex
                self.pending[request] = {'client': key[0], 'camera': camera, 'created': time.time()}
            deadline = time.monotonic() + 6
            while time.monotonic() < deadline:
                self.condition.wait(deadline - time.monotonic())
                cached = self.images.get(key)
                if cached and time.time() - cached['received'] < self.interval():
                    return cached['data']
            return None

    def upload(self, values):
        request, client, camera = (identifier(values.get(k)) for k in ('id', 'client_id', 'camera_id'))
        data = base64.b64decode(values.get('image', ''), validate=True)
        if not 100 <= len(data) <= IMAGE_LIMIT or not data.startswith(b'\xff\xd8') or not data.endswith(b'\xff\xd9'):
            raise ValueError('JPEG snapshot must be at most 30 KiB')
        with self.condition:
            pending = self.pending.get(request)
            if not pending or pending['client'] != client or pending['camera'] != camera or time.time() - pending['created'] > 15:
                raise ValueError('Snapshot was not requested or the request expired')
            age = float(values['age_seconds']) if 'age_seconds' in values else time.time() - float(values.get('captured', 0))
            if not 0 <= age <= max(30, self.interval() * 3):
                raise ValueError('Snapshot is stale')
            self.images[(client, camera)] = {'data': data, 'received': time.time()}
            if len(self.images) > 64:
                oldest = min(self.images, key=lambda k: self.images[k]['received'])
                self.images.pop(oldest)
            self.pending.pop(request)
            self.condition.notify_all()
        return {'ok': True}

    def input_preview(self):
        inventory = self.inventory()
        client = inventory['client_id']
        item = self.registry().get(client, {})
        source = item.get('input_preview_key')
        if not inventory['connected'] or not item.get('input_preview_supported') or not source: return None
        key = (client, source)
        with self.condition:
            if self.registry().get(client, {}).get('input_preview_key') != source: return None
            cached = self.preview_images.get(key)
            if cached and time.time() - cached['received'] < 5: return cached['data']
            request = next((r for r, d in self.preview_pending.items() if (d['client'], d['source']) == key and time.time() - d['created'] < 12), None)
            if request is None:
                if len(self.preview_pending) >= 64: return None
                request = uuid.uuid4().hex
                self.preview_pending[request] = {'client': client, 'source': source, 'created': time.time()}
            deadline = time.monotonic() + 6
            while time.monotonic() < deadline:
                self.condition.wait(deadline - time.monotonic())
                if self.registry().get(client, {}).get('input_preview_key') != source: return None
                cached = self.preview_images.get(key)
                if cached and time.time() - cached['received'] < 5: return cached['data']
        return None

    def upload_preview(self, values):
        request, client = identifier(values.get('id')), identifier(values.get('client_id'))
        source = text(values.get('source_key'), 64, True)
        data = base64.b64decode(values.get('image', ''), validate=True)
        if not 100 <= len(data) <= IMAGE_LIMIT or not data.startswith(b'\xff\xd8') or not data.endswith(b'\xff\xd9'):
            raise ValueError('JPEG preview must be at most 30 KiB')
        with self.condition:
            pending = self.preview_pending.get(request)
            if not pending or pending['client'] != client or pending['source'] != source or time.time() - pending['created'] > 15:
                raise ValueError('Input preview was not requested or expired')
            if self.registry().get(client, {}).get('input_preview_key') != source: raise ValueError('Preview source changed')
            if not 0 <= float(values.get('age_seconds', 1000)) <= 30: raise ValueError('Input preview is stale')
            self.preview_images[(client, source)] = {'data': data, 'received': time.time()}
            if len(self.preview_images) > 64: self.preview_images.pop(min(self.preview_images, key=lambda k:self.preview_images[k]['received']))
            self.preview_pending.pop(request)
            self.condition.notify_all()
        return {'ok': True}


def handle(handler, method):
    path = urlsplit(handler.path).path
    get_routes = ('/api/client-admin', '/api/cameras', '/api/camera-image', '/api/camera-original', '/api/input-preview-image')
    post_routes = ('/api/client-admin', '/api/client-agent', '/api/camera-upload', '/api/input-preview-upload')
    if path not in (get_routes if method == 'GET' else post_routes):
        return False
    origin = handler.server.origin
    admin = path not in ('/api/client-agent', '/api/camera-upload', '/api/input-preview-upload')
    token = origin.control_token if admin else origin.token
    if not hmac.compare_digest(handler.headers.get('Authorization', '').encode(), ('Bearer ' + token).encode()):
        handler.json(401, {'error': 'Authentication required'})
        return True
    try:
        control = origin.clients
        if method == 'POST':
            size = int(handler.headers.get('Content-Length', '0'))
            if not 0 < size <= 192 * 1024:
                raise ValueError('Request too large')
            raw = handler.rfile.read(size)
            if len(raw) != size:
                raise ValueError('Incomplete request')
            values = json.loads(raw)
            if not isinstance(values, dict):
                raise ValueError('Expected object')
            result = control.configure(values) if admin else control.agent(values) if path == '/api/client-agent' else control.upload_preview(values) if path == '/api/input-preview-upload' else control.upload(values)
        elif path == '/api/client-admin':
            result = control.admin()
        elif path == '/api/cameras':
            result = control.inventory()
        elif path == '/api/input-preview-image':
            data = control.input_preview()
            if data is None: handler.json(503, {'error': 'Input preview unavailable; update Windows client and enable live preview for the selected source'})
            else: handler.response(200, data, 'image/jpeg', 'private,no-store')
            return True
        else:
            camera = parse_qs(urlsplit(handler.path).query).get('id', [''])[0]
            identifier(camera)
            if path == '/api/camera-original':
                result = control.original(camera)
                if result is None:
                    handler.json(404, {'error': 'Camera not found'})
                    return True
            else:
                data = control.image(camera)
                if data is None:
                    handler.json(503, {'error': 'Windows camera snapshot unavailable; check the client and camera connection'})
                else:
                    handler.response(200, data, 'image/jpeg', 'private,no-store')
                return True
        handler.json(200, result)
    except (ValueError, KeyError, TypeError, AttributeError) as error:
        handler.json(400, {'error': str(error)})
    except (OSError, sqlite3.Error) as error:
        handler.json(503, {'error': 'Client settings storage is temporarily unavailable'})
    return True
