'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

function element() {
    return {hidden: false, disabled: false, textContent: '', children: [], listeners: {}, dataset: {csrf: 'test-csrf'},
        addEventListener(name, callback) { this.listeners[name] = callback; },
        append(...items) { this.children.push(...items); },
        replaceChildren(...items) { this.children = items; }};
}

async function check(responses) {
    const ids = ['obsPanel', 'obsPanelControls', 'obsPanelStatus', 'obsScene', 'obsCamera', 'obsSources',
        'obsCurrentScene', 'obsActiveSources', 'obsCameraLabel', 'obsSetCamera', 'obsRefresh', 'obsSetScene'];
    const nodes = Object.fromEntries(ids.map(id => [id, element()]));
    nodes.obsPanel.querySelectorAll = () => [nodes.obsRefresh, nodes.obsSetScene, nodes.obsSetCamera];
    const requests = [];
    const context = {
        document: {getElementById: id => nodes[id], createElement: element},
        Option: function(text, value) { this.text = text; this.value = value; },
        URLSearchParams, AbortController,
        setTimeout(callback, delay) { if (delay === 750) queueMicrotask(callback); return 1; },
        clearTimeout() {},
        async fetch(url, options) {
            requests.push({url, options});
            const result = responses.shift();
            assert.ok(result, 'The browser made an unexpected extra request');
            return {ok: result.ok !== false, redirected: result.redirected || false,
                headers: {get: () => 'application/json'}, json: async () => result.body};
        },
    };
    vm.runInNewContext(fs.readFileSync(require.resolve('./obs-panel.js'), 'utf8'), context);
    const promise = nodes.obsRefresh.listeners.click();
    assert.equal(nodes.obsRefresh.disabled, true);
    await promise;
    assert.equal(nodes.obsRefresh.disabled, false);
    return {nodes, requests};
}

(async () => {
    const data = {ok: true, scene: 'Program', scenes: ['Program', 'Backup'], items: [
        {name: 'Camera', id: 2, scene: 'Program', enabled: true, camera: true, children: []}]};
    const {nodes, requests} = await check([
        {body: {ok: true, pending: true, id: 7}},
        {body: {ok: true, pending: true, id: 7}},
        {body: data},
    ]);
    assert.deepEqual(requests.map(request => request.url), [
        '/live/obs-panel-api.php', '/live/obs-panel-api.php?id=7', '/live/obs-panel-api.php?id=7']);
    assert.equal(nodes.obsCurrentScene.textContent, 'Program');
    assert.equal(nodes.obsActiveSources.textContent, 'Camera');
    assert.equal(nodes.obsSources.children.length, 1);
    assert.equal(nodes.obsPanelControls.hidden, false);
    const failed = await check([{ok: false, body: {ok: false, message: 'OBS connection failed'}}]);
    assert.equal(failed.nodes.obsPanelStatus.textContent, 'OBS connection failed');
    assert.equal(failed.nodes.obsPanelControls.hidden, true);
    const redirect = await check([{redirected: true}]);
    assert.match(redirect.nodes.obsPanelStatus.textContent, /دوباره وارد/);
    console.log('PASS: list button polls pending Windows commands, renders the received sources, and recovers after error or expired login');
})().catch(error => { console.error(error); process.exitCode = 1; });
