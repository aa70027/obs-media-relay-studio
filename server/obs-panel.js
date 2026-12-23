(() => {
    const get = id => document.getElementById(id);
    const panel = get('obsPanel');
    if (!panel) return;
    const controls = get('obsPanelControls');
    const status = get('obsPanelStatus');
    const scenes = get('obsScene');
    const cameras = get('obsCamera');
    const sources = get('obsSources');
    let current = null;
    let cameraChoices = [];
    let busy = false;

    async function readResponse(url, options = {}) {
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), 9000);
        try {
            const response = await fetch(url, {cache: 'no-store', credentials: 'same-origin', ...options, signal: controller.signal});
            if (response.redirected) throw new Error('برای کنترل OBS دوباره وارد سایت شوید.');
            const type = response.headers.get('content-type') || '';
            if (!type.includes('application/json')) throw new Error('پاسخ کنترل OBS معتبر نیست. صفحه را تازه کنید.');
            const data = await response.json();
            if (!response.ok || !data.ok) throw new Error(data.message || 'دریافت وضعیت OBS ناموفق بود.');
            return data;
        } finally { clearTimeout(timeout); }
    }

    function render(data) {
        current = data;
        get('obsCurrentScene').textContent = data.scene || '—';
        const activeSources = data.items.filter(item => item.enabled)
            .flatMap(item => [item.name, ...item.children.filter(child => child.enabled).map(child => child.name)]);
        get('obsActiveSources').textContent = activeSources.join('، ') || '—';
        scenes.replaceChildren(...data.scenes.map(scene => new Option(scene, scene, false, scene === data.scene)));
        cameraChoices = data.items.flatMap(item => item.children.length ? (item.enabled ? item.children : []) : [item])
            .filter(item => item.camera);
        cameras.replaceChildren(...cameraChoices.map((item, index) => new Option(item.name, index, false, item.enabled)));
        get('obsCameraLabel').hidden = cameraChoices.length === 0;
        get('obsSetCamera').hidden = cameraChoices.length === 0;
        sources.replaceChildren();
        function appendItems(list, items) {
            for (const item of items) {
                const row = document.createElement('li');
                const input = document.createElement('input');
                input.type = 'checkbox';
                input.checked = item.enabled;
                input.addEventListener('change', () => request('source', {
                    scene: item.scene, id: item.id, name: item.name, enabled: input.checked ? '1' : '0'
                }));
                const label = document.createElement('label');
                label.append(input, ' ' + item.name);
                row.append(label);
                if (item.children.length) {
                    const nested = document.createElement('ul');
                    appendItems(nested, item.children);
                    row.append(nested);
                }
                list.append(row);
            }
        }
        appendItems(sources, data.items);
        controls.hidden = false;
    }

    async function request(action, fields = {}) {
        if (busy) return;
        busy = true;
        for (const input of panel.querySelectorAll('button, input, select')) input.disabled = true;
        status.textContent = 'در حال ارتباط با OBS…';
        try {
            const options = {cache: 'no-store'};
            if (action) {
                options.method = 'POST';
                options.body = new URLSearchParams({
                    action, csrf: panel.dataset.csrf, program: current.scene, ...fields
                });
            }
            let data = await readResponse('/live/obs-panel-api.php', options);
            const deadline = Date.now() + 35000;
            while (data.pending) {
                if (!Number.isSafeInteger(data.id) || Date.now() > deadline) throw new Error('پاسخ برنامهٔ ویندوز نرسید. اتصال برنامه به سرور و OBS را بررسی کنید.');
                status.textContent = 'در انتظار پاسخ OBS از برنامهٔ ویندوز…';
                await new Promise(resolve => setTimeout(resolve, 750));
                data = await readResponse('/live/obs-panel-api.php?id=' + data.id);
            }
            render(data);
            status.textContent = action ? 'تغییر در OBS اعمال شد.' : 'فهرست OBS دریافت شد.';
        } catch (error) {
            controls.hidden = true;
            status.textContent = error.name === 'AbortError' ? 'زمان پاسخ تمام شد. دوباره تلاش کنید.' : error.message;
        } finally {
            busy = false;
            for (const input of panel.querySelectorAll('button, input, select')) input.disabled = false;
        }
    }

    get('obsRefresh').addEventListener('click', () => request());
    get('obsSetScene').addEventListener('click', () => request('scene', {scene: scenes.value}));
    get('obsSetCamera').addEventListener('click', () => {
        const item = cameraChoices[Number(cameras.value)];
        if (item) request('camera', {scene: item.scene, id: item.id, name: item.name});
    });
})();
