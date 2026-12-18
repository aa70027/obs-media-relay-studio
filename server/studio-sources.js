(() => {
    const section = document.getElementById('studioSources');
    if (!section) return;
    const current = document.getElementById('studioSourceCurrent');
    const choices = document.getElementById('studioSourceChoices');
    const change = document.getElementById('studioSourceChange');
    const status = document.getElementById('studioSourceStatus');
    const obs = document.getElementById('obsPanel');
    const endpoint = '/live/studio-sources.php';
    let client = null;
    let active = '';
    let command = null;
    let busy = false;
    let submitting = false;
    let inventoryKey = '';

    async function request(url, options) {
        const response = await fetch(url, {cache: 'no-store', ...options});
        if (response.redirected) throw new Error('برای کنترل فرستنده دوباره وارد شوید.');
        const result = await response.json();
        if (!response.ok || result.error) throw new Error(result.error || 'خطا در ارتباط با سرویس کنترل.');
        return result;
    }

    function buttons() {
        choices.disabled = submitting || !client || !choices.options.length;
        change.disabled = choices.disabled || !choices.value || choices.value === active || !!command;
    }

    async function refresh() {
        if (busy || submitting || document.hidden) return;
        busy = true;
        try {
            const result = await request(endpoint);
            const known = result.inventory;
            if (obs) obs.hidden = !!known && known.kind !== 'obs';
            const inventory = result.online && known ? known : null;
            const previousChoice = client === result.client_id ? choices.value : '';
            client = inventory ? result.client_id : null;
            active = inventory ? inventory.selected : '';
            const enabled = inventory ? inventory.sources.filter(item => item.enabled) : [];
            const selected = enabled.find(item => item.id === active);
            current.textContent = selected?.name || '—';
            const nextKey = JSON.stringify([client, active, enabled]);
            if (inventoryKey !== nextKey) {
                choices.replaceChildren(...enabled.map(item => new Option(item.name, item.id)));
                if (enabled.some(item => item.id === previousChoice) && previousChoice !== active) choices.value = previousChoice;
                else if (selected) choices.value = selected.id;
                inventoryKey = nextKey;
            }
            if (command) {
                const reply = await request(`${endpoint}?id=${command.id}`);
                if (reply.state === 'done' && active === command.source) {
                    status.textContent = 'سورس تصویر در برنامهٔ ویندوز انتخاب شد.';
                    choices.value = active;
                    command = null;
                } else if (['failed', 'superseded', 'expired'].includes(reply.state) || Date.now() > command.until) {
                    status.textContent = 'تغییر سورس در برنامهٔ ویندوز تأیید نشد.';
                    command = null;
                }
            } else if (!client) {
                status.textContent = result.online ? 'برای کنترل سورس‌ها، برنامهٔ ویندوز را به‌روز کنید.' : 'فرستندهٔ ویندوز آنلاین نیست.';
            } else if (!status.dataset.action) {
                status.textContent = enabled.length ? '' : 'هیچ سورس تصویری در برنامهٔ ویندوز فعال نیست.';
            }
        } catch (error) {
            client = null;
            if (command && Date.now() > command.until) command = null;
            status.textContent = error.message;
        } finally {
            busy = false;
            buttons();
        }
    }

    choices.addEventListener('change', buttons);
    change.addEventListener('click', async () => {
        if (!client || !choices.value || command || submitting) return;
        const source = choices.value;
        submitting = true;
        buttons();
        status.dataset.action = 'true';
        status.textContent = 'در انتظار تأیید برنامهٔ ویندوز…';
        try {
            const result = await request(endpoint, {method: 'POST', body: new URLSearchParams({
                csrf: section.dataset.csrf, client_id: client, source_id: source
            })});
            command = {id: result.id, source, until: Date.now() + 30000};
        } catch (error) { status.textContent = error.message; }
        finally { submitting = false; buttons(); }
    });

    document.addEventListener('visibilitychange', refresh);
    refresh();
    setInterval(refresh, 4000);
})();
