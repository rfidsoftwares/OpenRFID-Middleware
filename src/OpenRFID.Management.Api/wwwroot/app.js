document.addEventListener('DOMContentLoaded', () => {
    // --- State Variables ---
    let activeConfig = null;
    let isStreamPaused = false;
    let tagSocket = null;
    let logSocket = null;
    let processedTagCount = 0;
    let storedApiKey = localStorage.getItem('openrfid_api_key') || '';
    let currentHwReaderId = null;
    const readerRuntimeStates = {}; // Keyed by readerId: { isConnected: bool, isScanning: bool, state: string|number }

    function escapeHtml(str) {
        if (str == null) return '';
        return String(str)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#039;');
    }

    // --- DOM Elements ---
    const tabBtns = document.querySelectorAll('.tab-btn');
    const tabContents = document.querySelectorAll('.tab-content');

    const wsStatusDot = document.querySelector('#ws-status-pill .status-dot');
    const wsStatusText = document.getElementById('ws-status-text');
    const connectedReadersCountEl = document.getElementById('connected-readers-count');
    const tagsProcessedCountEl = document.getElementById('tags-processed-count');
    const offlineQueueCountEl = document.getElementById('offline-queue-count');

    const telemetryTableBody = document.getElementById('telemetry-table-body');
    const btnPauseStream = document.getElementById('btn-pause-stream');
    const btnClearStream = document.getElementById('btn-clear-stream');
    const btnSimulateTag = document.getElementById('btn-simulate-tag');

    const readersGrid = document.getElementById('readers-grid');
    const btnAddReader = document.getElementById('btn-add-reader');

    const slidingWindowInput = document.getElementById('sliding-window-sec');
    const dailyUniqueToggle = document.getElementById('daily-unique-toggle');
    const minRssiInput = document.getElementById('min-rssi');
    const rssiValSpan = document.getElementById('rssi-val');
    const antennaMaskInput = document.getElementById('antenna-mask');
    const epcRegexInput = document.getElementById('epc-regex');
    const testEpcsInput = document.getElementById('test-epcs-input');
    const regexResultsContainer = document.getElementById('regex-results-container');
    const btnTestRegex = document.getElementById('btn-test-regex');
    const btnSaveFilters = document.getElementById('btn-save-filters');

    const httpMethodSelect = document.getElementById('http-method');
    const targetUrlInput = document.getElementById('target-url');
    const triggerModeSelect = document.getElementById('trigger-mode');
    const templateFormatSelect = document.getElementById('template-format');
    const customTemplateInput = document.getElementById('custom-template');
    const btnPreviewTemplate = document.getElementById('btn-preview-template');
    const templatePreviewOutput = document.getElementById('template-preview-output');
    const btnSaveDispatcher = document.getElementById('btn-save-dispatcher');

    const logConsoleBody = document.getElementById('log-console-body');
    const btnClearLogs = document.getElementById('btn-clear-logs');

    // Reader Add/Edit Modal
    const readerModal = document.getElementById('reader-modal');
    const btnCloseModal = document.getElementById('btn-close-modal');
    const btnCancelModal = document.getElementById('btn-cancel-modal');
    const btnSaveReaderModal = document.getElementById('btn-save-reader-modal');
    const modalReaderTitle = document.getElementById('modal-reader-title');
    const modalIsEdit = document.getElementById('modal-is-edit');
    const modalOriginalId = document.getElementById('modal-original-id');
    const modalReaderId = document.getElementById('modal-reader-id');
    const modalBrandName = document.getElementById('modal-brand-name');
    const modalProviderId = document.getElementById('modal-provider-id');
    const modalIp = document.getElementById('modal-ip');
    const modalPort = document.getElementById('modal-port');
    const modalRfPower = document.getElementById('modal-rf-power');
    const modalRegion = document.getElementById('modal-region');
    const modalEnableTid = document.getElementById('modal-enable-tid');
    const modalDistanceMethod = document.getElementById('modal-distance-method');
    const modalRssi1m = document.getElementById('modal-rssi-1m');
    const modalPathLossExp = document.getElementById('modal-path-loss-exp');
    const modalCloudApiKey = document.getElementById('modal-cloud-api-key');
    const modalCloudSyncFreq = document.getElementById('modal-cloud-sync-freq');
    const modalCloudWarehouse = document.getElementById('modal-cloud-warehouse');
    const btnToggleKeyVisibility = document.getElementById('btn-toggle-key-visibility');
    const btnVerifyModalKey = document.getElementById('btn-verify-modal-key');
    const modalKeyVerifyFeedback = document.getElementById('modal-key-verify-feedback');

    // Cloud Integration Section
    const cloudBaseUrlInput = document.getElementById('cloud-base-url');
    const cloudActiveEpcToggle = document.getElementById('cloud-active-epc-toggle');
    const cloudCatalogStatus = document.getElementById('cloud-catalog-status');
    const btnCloudSyncCatalog = document.getElementById('btn-cloud-sync-catalog');
    const btnTestCloudEndpoint = document.getElementById('btn-test-cloud-endpoint');
    const btnSaveCloudConfig = document.getElementById('btn-save-cloud-config');
    const cloudTestResultBox = document.getElementById('cloud-test-result-box');

    // Hardware Settings Modal
    const hardwareModal = document.getElementById('hardware-settings-modal');
    const hwModalReaderTitle = document.getElementById('hw-modal-reader-title');
    const hwModalReaderSub = document.getElementById('hw-modal-reader-sub');
    const hwRfPower = document.getElementById('hw-rf-power');
    const hwPowerVal = document.getElementById('hw-power-val');
    const hwFrequencyRegion = document.getElementById('hw-frequency-region');
    const hwWorkMode = document.getElementById('hw-work-mode');
    const hwOutputMode = document.getElementById('hw-output-mode');
    const hwReadInterval = document.getElementById('hw-read-interval');
    const hwSameIdInterval = document.getElementById('hw-same-id-interval');
    const hwEnableTid = document.getElementById('hw-enable-tid');
    const hwDistanceMethod = document.getElementById('hw-distance-method');
    const hwRssi1m = document.getElementById('hw-rssi-1m');
    const hwPathLossExp = document.getElementById('hw-path-loss-exp');
    const hwBuzzerToggle = document.getElementById('hw-buzzer-toggle');
    const hwBeepDuration = document.getElementById('hw-beep-duration');

    // Single Read & Write Elements
    const singleReadResultBox = document.getElementById('single-read-result-box');
    const singleReadText = document.getElementById('single-read-text');
    const btnCopyReadEpc = document.getElementById('btn-copy-read-epc');
    const writeTagNewEpc = document.getElementById('write-tag-new-epc');
    const writeTagPwd = document.getElementById('write-tag-pwd');
    const writeTagStatusBox = document.getElementById('write-tag-status-box');

    // --- Authenticated fetch helper ---
    async function authFetch(url, options = {}) {
        options.headers = options.headers || {};
        if (storedApiKey) {
            options.headers['X-API-Key'] = storedApiKey;
        }
        return fetch(url, options);
    }

    // --- Init Application ---
    initTabs();
    initWebSockets();
    loadSystemHealth();
    loadConfig();

    setInterval(loadSystemHealth, 3000);

    // --- Tab Navigation ---
    function initTabs() {
        tabBtns.forEach(btn => {
            btn.addEventListener('click', () => {
                tabBtns.forEach(b => b.classList.remove('active'));
                tabContents.forEach(c => c.classList.remove('active'));

                btn.classList.add('active');
                const targetTab = document.getElementById(`tab-${btn.dataset.tab}`);
                if (targetTab) targetTab.classList.add('active');
            });
        });
    }

    // --- System Status & Metrics Fetching ---
    async function loadSystemHealth() {
        try {
            const res = await authFetch('/api/v1/status');
            if (!res.ok) return;
            const health = await res.json();

            connectedReadersCountEl.textContent = `${health.connectedReadersCount}/${health.totalReadersCount}`;
            offlineQueueCountEl.textContent = health.offlineQueueCount.toLocaleString();

            if (processedTagCount === 0) {
                processedTagCount = health.totalFilteredTagsCount;
                tagsProcessedCountEl.textContent = processedTagCount.toLocaleString();
            }

            if (health.readerStatuses && Array.isArray(health.readerStatuses)) {
                let changed = false;
                health.readerStatuses.forEach(s => {
                    const isConn = (s.state === 2 || s.state === 'Connected' || s.state === 'connected');
                    const isScan = !!s.isScanning;
                    const prev = readerRuntimeStates[s.readerId];
                    if (!prev || prev.isConnected !== isConn || prev.isScanning !== isScan) {
                        changed = true;
                    }
                    readerRuntimeStates[s.readerId] = {
                        isConnected: isConn,
                        isScanning: isScan,
                        state: s.state,
                        lastSeen: s.lastSeenUtc
                    };
                });
                if (changed && activeConfig && activeConfig.readers) {
                    renderReadersGrid();
                }
            }
        } catch (err) {
            console.error('Failed to fetch health status:', err);
        }
    }

    // --- Load Configuration ---
    async function loadConfig() {
        try {
            const res = await authFetch('/api/v1/config');
            if (!res.ok) return;
            activeConfig = await res.json();

            // Populate Filter tab
            if (activeConfig.filter) {
                slidingWindowInput.value = activeConfig.filter.slidingWindowSeconds || 5.0;
                dailyUniqueToggle.checked = !!activeConfig.filter.dailyUniqueEnabled;
                minRssiInput.value = activeConfig.filter.minRssiDbm || -75;
                rssiValSpan.textContent = minRssiInput.value;
                antennaMaskInput.value = activeConfig.filter.antennaMask || '';
                epcRegexInput.value = activeConfig.filter.epcRegexPattern || '';
            }

            // Populate Dispatcher tab
            if (activeConfig.dispatch) {
                httpMethodSelect.value = activeConfig.dispatch.httpMethod || 'POST';
                targetUrlInput.value = activeConfig.dispatch.targetUrl || 'http://localhost:8080/api/v1/tags';
                triggerModeSelect.value = activeConfig.dispatch.triggerMode || 'Instant';
                templateFormatSelect.value = activeConfig.dispatch.templateFormat || 'json';
                customTemplateInput.value = activeConfig.dispatch.customTemplate || '';
            }

            // Populate Cloud section
            if (activeConfig.cloud) {
                if (cloudBaseUrlInput) cloudBaseUrlInput.value = activeConfig.cloud.baseEndpointUrl || 'https://asia-south1-myshopassistant-9b7ac.cloudfunctions.net/deviceApi';
                if (cloudActiveEpcToggle) cloudActiveEpcToggle.checked = !!activeConfig.cloud.enableActiveEpcFilter;
            }
            loadCloudStatus();

            // Render Readers
            renderReadersGrid();
        } catch (err) {
            console.error('Failed to load config:', err);
        }
    }

    // --- WebSockets Streaming ---
    function initWebSockets() {
        const protocol = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
        const host = window.location.host;
        const authQuery = storedApiKey ? `?apiKey=${encodeURIComponent(storedApiKey)}` : '';

        // Tag WebSocket
        tagSocket = new WebSocket(`${protocol}//${host}/ws/tags${authQuery}`);

        tagSocket.onopen = () => {
            wsStatusDot.className = 'status-dot connected';
            wsStatusText.textContent = 'Live Connected';
            appendLog('Connected to Live Tag WebSocket stream.');
        };

        tagSocket.onclose = () => {
            wsStatusDot.className = 'status-dot disconnected';
            wsStatusText.textContent = 'Disconnected';
            setTimeout(initWebSockets, 3000);
        };

        tagSocket.onmessage = (event) => {
            if (isStreamPaused) return;
            try {
                const data = JSON.parse(event.data);
                if (data.tag) {
                    addTagToTable(data.tag, data.type);
                    if (data.type === 'filtered') {
                        processedTagCount++;
                        tagsProcessedCountEl.textContent = processedTagCount.toLocaleString();
                    }
                }
            } catch (err) {
                console.error('Error parsing tag WS payload:', err);
            }
        };

        // Log WebSocket
        logSocket = new WebSocket(`${protocol}//${host}/ws/logs${authQuery}`);
        logSocket.onmessage = (event) => {
            try {
                const data = JSON.parse(event.data);
                if (data.message) {
                    appendLog(data.message);
                }
            } catch (err) { }
        };
    }

    function formatScanTime(val) {
        if (!val) return new Date().toLocaleTimeString();
        const d = new Date(val);
        return isNaN(d.getTime()) ? new Date().toLocaleTimeString() : d.toLocaleTimeString();
    }

    function addTagToTable(tag, streamType) {
        if (!tag) return;
        if (telemetryTableBody.querySelector('.empty-row')) {
            telemetryTableBody.innerHTML = '';
        }

        const epc = tag.epc || tag.EPC || 'UNKNOWN_EPC';
        const tid = tag.tid || tag.TID || (tag.extraMetadata && (tag.extraMetadata.TID || tag.extraMetadata.tid)) || '-';
        const readerId = tag.readerId || tag.ReaderId || 'Reader';
        const port = tag.antennaPort || tag.AntennaPort || 1;
        const rawRssi = (tag.rssi != null) ? tag.rssi : (tag.RSSI != null ? tag.RSSI : -60.0);
        const rssiNum = typeof rawRssi === 'number' ? rawRssi : parseFloat(rawRssi) || -60.0;
        const tagCount = tag.readCount || tag.ReadCount || 1;

        const now = Date.now();
        const firstSeenVal = tag.firstSeenTime || tag.FirstSeenTime || tag.timestampUtc || now;
        const lastSeenVal = tag.lastSeenTime || tag.LastSeenTime || now;

        const lastScanStr = formatScanTime(lastSeenVal);
        const rssiPct = Math.max(0, Math.min(100, (rssiNum + 100) * 1.25));

        // Distance & Zone extraction
        const rawDist = (tag.estimatedDistanceM != null) ? tag.estimatedDistanceM : (tag.EstimatedDistanceM != null ? tag.EstimatedDistanceM : (tag.extraMetadata && (tag.extraMetadata.EstimatedDistanceM || tag.extraMetadata.estimatedDistanceM)));
        const distNum = (rawDist != null && !isNaN(parseFloat(rawDist))) ? parseFloat(rawDist) : null;
        const zone = tag.distanceZone || tag.DistanceZone || (tag.extraMetadata && (tag.extraMetadata.DistanceZone || tag.extraMetadata.distanceZone)) || '';

        function renderDistanceBadge(d, z) {
            if (d == null) return `<span style="color:#64748b;">-</span>`;
            let zoneCls = 'zone-near';
            if (z === 'Immediate') zoneCls = 'zone-immediate';
            else if (z === 'Near') zoneCls = 'zone-near';
            else if (z === 'Mid') zoneCls = 'zone-mid';
            else if (z === 'Far') zoneCls = 'zone-far';
            return `<span class="distance-badge ${zoneCls}">~${d.toFixed(2)}m <small>${z}</small></span>`;
        }

        // Check if row already exists for this EPC
        const rowId = `tag-row-${epc.replace(/[^a-zA-Z0-9]/g, '_')}`;
        let tr = document.getElementById(rowId);

        if (tr) {
            // Update existing row in place (position stays fixed)
            const prevCount = parseInt(tr.dataset.readCount || '1', 10);
            const newCount = tagCount > prevCount ? tagCount : prevCount + 1;
            tr.dataset.readCount = newCount;

            // Only update Last Scan (cells[1]), First Scan (cells[0]) remains fixed from first read
            tr.cells[1].textContent = lastScanStr;

            if (tid !== '-' && (!tr.cells[3].textContent || tr.cells[3].textContent === '-')) {
                tr.cells[3].textContent = tid;
                tr.cells[3].style.color = '#c084fc';
                tr.cells[3].style.fontWeight = '600';
            }
            tr.cells[4].textContent = readerId;
            tr.cells[5].textContent = `Port ${port}`;
            tr.cells[6].innerHTML = `
                <div class="rssi-pill">
                    <span>${rssiNum.toFixed(1)} dBm</span>
                    <div class="rssi-bar"><div class="rssi-fill" style="width: ${rssiPct}%"></div></div>
                </div>
            `;
            tr.cells[7].innerHTML = renderDistanceBadge(distNum, zone);
            tr.cells[8].textContent = newCount.toLocaleString();
            tr.cells[9].innerHTML = `<span class="status-badge ${streamType}">${streamType.toUpperCase()}</span>`;

            // Row position remains fixed; provide subtle highlight pulse on re-read
            tr.style.transition = 'background-color 0.2s ease';
            tr.style.backgroundColor = 'rgba(56, 189, 248, 0.2)';
            setTimeout(() => { tr.style.backgroundColor = ''; }, 350);
        } else {
            // New tag row
            const firstScanStr = formatScanTime(firstSeenVal);
            let firstEpoch = new Date(firstSeenVal).getTime();
            if (isNaN(firstEpoch)) firstEpoch = now;

            tr = document.createElement('tr');
            tr.id = rowId;
            tr.dataset.readCount = tagCount;
            tr.dataset.firstScanEpoch = firstEpoch;
            tr.innerHTML = `
                <td style="color: #94a3b8; font-variant-numeric: tabular-nums;">${firstScanStr}</td>
                <td style="color: #38bdf8; font-variant-numeric: tabular-nums; font-weight: 500;">${lastScanStr}</td>
                <td class="font-mono" style="color: #38bdf8; font-weight:600;">${escapeHtml(epc)}</td>
                <td class="font-mono" style="color: ${tid !== '-' ? '#c084fc' : '#64748b'}; font-weight: ${tid !== '-' ? '600' : 'normal'};">${escapeHtml(tid)}</td>
                <td>${escapeHtml(readerId)}</td>
                <td>Port ${port}</td>
                <td>
                    <div class="rssi-pill">
                        <span>${rssiNum.toFixed(1)} dBm</span>
                        <div class="rssi-bar"><div class="rssi-fill" style="width: ${rssiPct}%"></div></div>
                    </div>
                </td>
                <td>${renderDistanceBadge(distNum, zone)}</td>
                <td style="font-weight: 600;">${tagCount}</td>
                <td><span class="status-badge ${streamType}">${streamType.toUpperCase()}</span></td>
            `;

            // Insert in ascending order of first scan time (earliest first read at top, later reads below)
            const rows = Array.from(telemetryTableBody.querySelectorAll('tr:not(.empty-row)'));
            let inserted = false;
            for (let i = 0; i < rows.length; i++) {
                const existingEpoch = parseInt(rows[i].dataset.firstScanEpoch, 10) || 0;
                if (firstEpoch < existingEpoch) {
                    telemetryTableBody.insertBefore(tr, rows[i]);
                    inserted = true;
                    break;
                }
            }
            if (!inserted) {
                telemetryTableBody.appendChild(tr);
            }

            // Keep maximum 500 unique tags in view
            if (telemetryTableBody.children.length > 500) {
                telemetryTableBody.removeChild(telemetryTableBody.lastChild);
            }
        }
    }

    function appendLog(msg) {
        const line = document.createElement('div');
        line.className = 'log-line';
        line.textContent = msg;
        logConsoleBody.appendChild(line);
        logConsoleBody.scrollTop = logConsoleBody.scrollHeight;
    }

    // --- UI Controls & Event Listeners ---
    minRssiInput.addEventListener('input', (e) => {
        rssiValSpan.textContent = e.target.value;
    });

    btnPauseStream.addEventListener('click', () => {
        isStreamPaused = !isStreamPaused;
        btnPauseStream.textContent = isStreamPaused ? '▶️ Resume Stream' : '⏸️ Pause Stream';
    });

    btnClearStream.addEventListener('click', () => {
        telemetryTableBody.innerHTML = `
            <tr class="empty-row">
                <td colspan="9">Waiting for incoming RFID tag reads...</td>
            </tr>`;
    });

    btnClearLogs.addEventListener('click', () => {
        logConsoleBody.innerHTML = '';
    });

    btnSimulateTag.addEventListener('click', async () => {
        try {
            await authFetch('/api/v1/simulate/tag', { method: 'POST' });
        } catch (err) {
            console.error('Failed to inject tag:', err);
        }
    });

    // --- Regex Tester ---
    btnTestRegex.addEventListener('click', async () => {
        const pattern = epcRegexInput.value.trim();
        const epcs = testEpcsInput.value.split('\n').map(s => s.trim()).filter(Boolean);

        if (!pattern) {
            regexResultsContainer.textContent = 'Please enter a valid regex pattern.';
            return;
        }

        try {
            const res = await authFetch('/api/v1/filters/test-regex', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ pattern, testEpcs: epcs })
            });

            const data = await res.json();
            if (data.results) {
                regexResultsContainer.innerHTML = data.results.map(r =>
                    `[${r.isMatch ? 'MATCH ✅' : 'REJECT ❌'}] ${r.epc}`
                ).join('\n');
            } else {
                regexResultsContainer.textContent = data.error || 'Error testing regex';
            }
        } catch (err) {
            regexResultsContainer.textContent = 'Failed to execute regex test request.';
        }
    });

    // --- Template Previewer ---
    btnPreviewTemplate.addEventListener('click', async () => {
        const format = templateFormatSelect.value;
        const customTemplate = customTemplateInput.value;

        try {
            const res = await authFetch('/api/v1/templates/preview', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ format, customTemplate })
            });

            const data = await res.json();
            if (data.rendered) {
                templatePreviewOutput.textContent = data.rendered;
            } else {
                templatePreviewOutput.textContent = data.error || 'Error rendering template';
            }
        } catch (err) {
            templatePreviewOutput.textContent = 'Failed to preview template.';
        }
    });

    // --- Save Filter Configuration ---
    btnSaveFilters.addEventListener('click', async () => {
        if (!activeConfig) return;

        activeConfig.filter = {
            slidingWindowSeconds: parseFloat(slidingWindowInput.value) || 5.0,
            dailyUniqueEnabled: dailyUniqueToggle.checked,
            minRssiDbm: parseFloat(minRssiInput.value),
            antennaMask: antennaMaskInput.value ? parseInt(antennaMaskInput.value) : null,
            epcRegexPattern: epcRegexInput.value.trim() || null
        };

        await saveConfigToServer();
    });

    // --- Save Dispatcher Configuration ---
    btnSaveDispatcher.addEventListener('click', async () => {
        if (!activeConfig) return;

        activeConfig.dispatch = {
            httpMethod: httpMethodSelect.value,
            targetUrl: targetUrlInput.value.trim(),
            triggerMode: triggerModeSelect.value,
            templateFormat: templateFormatSelect.value,
            customTemplate: customTemplateInput.value.trim() || null,
            periodicIntervalMs: 5000,
            batchCountThreshold: 100,
            customHeaders: {}
        };

        await saveConfigToServer();
    });

    async function saveConfigToServer() {
        try {
            const res = await authFetch('/api/v1/config', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(activeConfig)
            });

            if (res.ok) {
                appendLog('[Config] Configuration saved and hot-reloaded successfully.');
                loadConfig();
            } else {
                const err = await res.json();
                alert(`Error saving configuration: ${err.error}`);
            }
        } catch (err) {
            alert(`Network error saving configuration: ${err.message}`);
        }
    }

    // --- Readers Render & Actions ---
    function renderReadersGrid() {
        if (!activeConfig || !activeConfig.readers || activeConfig.readers.length === 0) {
            readersGrid.innerHTML = `
                <div class="card full-width" style="text-align: center; padding: 2.5rem;">
                    <div style="font-size: 2.5rem; margin-bottom: 0.5rem;">🔌</div>
                    <h3 style="margin-bottom: 0.5rem;">No Readers Configured Yet</h3>
                    <p style="color: #94a3b8; margin-bottom: 1.5rem;">Click 'Auto-Discover Devices' to find connected USB / LAN readers or '+ Add Reader' to add one manually.</p>
                    <button class="btn btn-primary" onclick="window.openDiscoveryModal()">🔍 Auto-Discover Devices</button>
                </div>
            `;
            return;
        }

        readersGrid.innerHTML = activeConfig.readers.map(r => {
            const powerStr = (r.powerDbm !== undefined && r.powerDbm !== null) ? `${r.powerDbm} dBm` : '30 dBm';
            const regionStr = r.frequencyRegion || 'US FCC (902-928 MHz)';
            const modeStr = r.workMode || 'Command';
            const targetStr = r.comPort || (r.ipAddress ? `${r.ipAddress}:${r.port || 6000}` : 'USB / Direct');

            const rtState = readerRuntimeStates[r.readerId] || { isConnected: false, isScanning: false };
            const isConnected = !!rtState.isConnected;
            const isScanning = !!rtState.isScanning;

            // Connect / Disconnect button
            const connectBtnHtml = !isConnected
                ? `<button class="btn btn-success btn-xs" onclick="toggleReaderConnection('${r.readerId}', true)" title="Connect to reader hardware">🔌 Connect</button>`
                : `<button class="btn btn-outline btn-xs btn-disconnect" onclick="toggleReaderConnection('${r.readerId}', false)" title="Disconnect reader hardware">🔌 Disconnect</button>`;

            // Scan / Pause button (Disabled until connected; changes to Pause when actively scanning)
            const scanBtnHtml = !isConnected
                ? `<button class="btn btn-secondary btn-xs btn-disabled" disabled title="Connect reader first to start reading">▶️ Start Scan</button>`
                : (!isScanning
                    ? `<button class="btn btn-success btn-xs" onclick="toggleReaderScan('${r.readerId}', true)" title="Start reading RFID tags">▶️ Start Scan</button>`
                    : `<button class="btn btn-warning btn-xs" onclick="toggleReaderScan('${r.readerId}', false)" title="Pause reading tags">⏸️ Pause</button>`);

            const statusBadgeHtml = isConnected
                ? (isScanning
                    ? `<span class="badge-status status-scanning" style="background: rgba(245,158,11,0.2); color: #fbbf24; border: 1px solid rgba(245,158,11,0.4); font-size: 0.72rem; padding: 0.15rem 0.5rem; border-radius: 9999px; font-weight: 600; display: inline-flex; align-items: center; gap: 4px;"><span style="width:6px;height:6px;border-radius:50%;background:#fbbf24;box-shadow:0 0 6px #fbbf24;display:inline-block;"></span> Scanning</span>`
                    : `<span class="badge-status status-connected" style="background: rgba(16,185,129,0.2); color: #34d399; border: 1px solid rgba(16,185,129,0.4); font-size: 0.72rem; padding: 0.15rem 0.5rem; border-radius: 9999px; font-weight: 600; display: inline-flex; align-items: center; gap: 4px;"><span style="width:6px;height:6px;border-radius:50%;background:#34d399;box-shadow:0 0 6px #34d399;display:inline-block;"></span> Connected</span>`)
                : `<span class="badge-status status-disconnected" style="background: rgba(100,116,139,0.2); color: #94a3b8; border: 1px solid rgba(100,116,139,0.3); font-size: 0.72rem; padding: 0.15rem 0.5rem; border-radius: 9999px; font-weight: 600; display: inline-flex; align-items: center; gap: 4px;"><span style="width:6px;height:6px;border-radius:50%;background:#64748b;display:inline-block;"></span> Disconnected</span>`;

            return `
            <div class="card reader-card" data-reader-id="${r.readerId}">
                <div class="reader-card-header">
                    <div>
                        <h3 style="margin: 0; color: #f8fafc;">${r.brandName || r.readerId}</h3>
                        <div class="font-mono" style="font-size: 0.8rem; color: #64748b; margin-top: 0.15rem;">ID: ${r.readerId}</div>
                    </div>
                    <div style="display: flex; gap: 0.4rem; align-items: center;">
                        ${r.cloudApiKey ? `<span style="font-size:0.7rem; background:rgba(56,189,248,0.15); color:#38bdf8; border:1px solid rgba(56,189,248,0.3); border-radius:4px; padding:1px 6px;">☁️ Cloud Linked</span>` : ''}
                        ${statusBadgeHtml}
                        <span class="badge-driver">${r.providerId}</span>
                    </div>
                </div>

                <div class="reader-params-grid">
                    <div class="reader-param-item">
                        <span class="reader-param-label">Target Port</span>
                        <span class="reader-param-val font-mono">${targetStr}</span>
                    </div>
                    <div class="reader-param-item">
                        <span class="reader-param-label">RF Power</span>
                        <span class="reader-param-val" style="color: #38bdf8;">${powerStr}</span>
                    </div>
                    <div class="reader-param-item">
                        <span class="reader-param-label">Region</span>
                        <span class="reader-param-val" style="font-size: 0.75rem;">${regionStr}</span>
                    </div>
                    <div class="reader-param-item">
                        <span class="reader-param-label">Work Mode</span>
                        <span class="reader-param-val">${modeStr}</span>
                    </div>
                    <div class="reader-param-item">
                        <span class="reader-param-label">TID Scan</span>
                        <span class="reader-param-val" style="color: ${r.enableTidScan ? '#34d399' : '#94a3b8'};">${r.enableTidScan ? 'ENABLED (ON)' : 'OFF'}</span>
                    </div>
                    <div class="reader-param-item">
                        <span class="reader-param-label">Distance Model</span>
                        <span class="reader-param-val" style="color: #38bdf8; font-size: 0.75rem;">${r.distanceEstimationMethod || 'RSSI (Path Loss)'}</span>
                    </div>
                </div>

                <div class="reader-card-actions">
                    ${connectBtnHtml}
                    ${scanBtnHtml}
                    <button class="btn btn-secondary btn-xs" onclick="openHardwareModal('${r.readerId}')" title="Configure RF power, frequency, buzzer, and tag read/write">⚙️ Hardware Settings</button>
                    <button class="btn btn-outline btn-xs" onclick="editReader('${r.readerId}')" title="Edit reader parameters">✏️ Edit</button>
                    <button class="btn btn-danger btn-xs" onclick="deleteReader('${r.readerId}')" title="Remove reader from middleware">🗑️ Remove</button>
                </div>
            </div>
            `;
        }).join('');
    }

    // --- Reader Connect / Disconnect Controls ---
    window.toggleReaderConnection = async function (readerId, connect) {
        const endpoint = connect
            ? `/api/v1/readers/${encodeURIComponent(readerId)}/connect`
            : `/api/v1/readers/${encodeURIComponent(readerId)}/disconnect`;
        try {
            appendLog(`[Reader] ${connect ? 'Connecting to' : 'Disconnecting from'} '${readerId}'...`);
            const res = await authFetch(endpoint, { method: 'POST' });
            const data = await res.json();
            if (res.ok) {
                appendLog(`[Reader] ${data.message || (connect ? 'Connected' : 'Disconnected')}`);
                if (!readerRuntimeStates[readerId]) readerRuntimeStates[readerId] = {};
                readerRuntimeStates[readerId].isConnected = connect;
                if (!connect) {
                    readerRuntimeStates[readerId].isScanning = false;
                }
                renderReadersGrid();
                await loadSystemHealth();
            } else {
                alert(`Failed to ${connect ? 'connect' : 'disconnect'} reader: ${data.error || 'Unknown error'}`);
            }
        } catch (err) {
            alert(`Connection error: ${err.message}`);
        }
    };

    // --- Reader Scan Controls ---
    window.toggleReaderScan = async function (readerId, start) {
        const state = readerRuntimeStates[readerId] || {};
        if (start && !state.isConnected) {
            alert(`Please connect reader '${readerId}' first before starting scan.`);
            return;
        }

        const endpoint = start
            ? `/api/v1/readers/${encodeURIComponent(readerId)}/scan/start`
            : `/api/v1/readers/${encodeURIComponent(readerId)}/scan/stop`;
        try {
            const res = await authFetch(endpoint, { method: 'POST' });
            const data = await res.json();
            if (res.ok) {
                appendLog(`[Reader] ${data.message || (start ? 'Scan started' : 'Scan paused')}`);
                if (!readerRuntimeStates[readerId]) readerRuntimeStates[readerId] = { isConnected: true };
                readerRuntimeStates[readerId].isScanning = start;
                renderReadersGrid();
                await loadSystemHealth();
            } else {
                alert(`Failed to change scan state: ${data.error || 'Unknown error'}`);
            }
        } catch (err) {
            alert(`Scan control error: ${err.message}`);
        }
    };

    window.startAllScanners = async function () {
        try {
            const res = await authFetch('/api/v1/readers/scan/start-all', { method: 'POST' });
            if (res.ok) {
                appendLog('[Scanners] Started scanning on all connected readers.');
                Object.keys(readerRuntimeStates).forEach(k => {
                    if (readerRuntimeStates[k].isConnected) {
                        readerRuntimeStates[k].isScanning = true;
                    }
                });
                renderReadersGrid();
                await loadSystemHealth();
            }
        } catch (err) {
            alert(`Error starting all scanners: ${err.message}`);
        }
    };

    window.stopAllScanners = async function () {
        try {
            const res = await authFetch('/api/v1/readers/scan/stop-all', { method: 'POST' });
            if (res.ok) {
                appendLog('[Scanners] Paused scanning on all connected readers.');
                Object.keys(readerRuntimeStates).forEach(k => {
                    readerRuntimeStates[k].isScanning = false;
                });
                renderReadersGrid();
                await loadSystemHealth();
            }
        } catch (err) {
            alert(`Error stopping scanners: ${err.message}`);
        }
    };

    window.triggerGlobalSingleRead = async function () {
        if (!activeConfig || !activeConfig.readers || activeConfig.readers.length === 0) {
            alert('No readers connected. Please add or discover a reader first.');
            return;
        }
        const firstReader = activeConfig.readers[0];
        openHardwareModal(firstReader.readerId);
        switchHwTab('tags');
        executeSingleRead();
    };

    // --- Reader CRUD Operations ---
    window.editReader = function (readerId) {
        const reader = activeConfig.readers.find(r => r.readerId === readerId);
        if (!reader) return;

        modalIsEdit.value = "true";
        modalOriginalId.value = readerId;
        modalReaderTitle.textContent = `Edit Reader: ${reader.readerId}`;
        modalReaderId.value = reader.readerId;
        modalBrandName.value = reader.brandName || '';
        modalProviderId.value = reader.providerId || 'Identium';
        modalIp.value = reader.ipAddress || reader.comPort || '';
        modalPort.value = reader.port || reader.baudRate || 6000;
        modalRfPower.value = reader.powerDbm || 30;
        modalRegion.value = reader.frequencyRegion || 'US_902_928';
        if (modalEnableTid) modalEnableTid.checked = !!reader.enableTidScan;
        if (modalDistanceMethod) modalDistanceMethod.value = reader.distanceEstimationMethod || 'RssiPathLoss';
        if (modalRssi1m) modalRssi1m.value = reader.rssiAtOneMeter != null ? reader.rssiAtOneMeter : -50;
        if (modalPathLossExp) modalPathLossExp.value = reader.pathLossExponent != null ? reader.pathLossExponent : 2.5;

        // Cloud settings
        if (modalCloudApiKey) {
            modalCloudApiKey.value = reader.cloudApiKey || '';
            modalCloudApiKey.type = 'password';
        }
        if (modalCloudSyncFreq) modalCloudSyncFreq.value = reader.cloudSyncFrequencyMs || 1000;
        if (modalCloudWarehouse) modalCloudWarehouse.value = reader.cloudWarehouseId || '';
        if (modalKeyVerifyFeedback) {
            modalKeyVerifyFeedback.style.display = 'none';
            modalKeyVerifyFeedback.textContent = '';
        }

        readerModal.classList.add('open');
    };

    window.deleteReader = async function (readerId) {
        if (!confirm(`Are you sure you want to remove reader '${readerId}' from OpenRFID Middleware?`)) {
            return;
        }

        try {
            const res = await authFetch(`/api/v1/config/readers/${encodeURIComponent(readerId)}`, {
                method: 'DELETE'
            });

            if (res.ok) {
                appendLog(`[Reader] Removed reader '${readerId}'.`);
                delete readerRuntimeStates[readerId];
                await loadConfig();
                await loadSystemHealth();
            } else {
                const err = await res.json();
                alert(`Failed to remove reader: ${err.error || 'Unknown error'}`);
            }
        } catch (err) {
            alert(`Error deleting reader: ${err.message}`);
        }
    };

    // --- Hardware Settings & Tag Operations Modal ---
    window.openHardwareModal = async function (readerId) {
        currentHwReaderId = readerId;
        const reader = activeConfig.readers.find(r => r.readerId === readerId);

        hwModalReaderTitle.textContent = `Reader Controls: ${reader ? (reader.brandName || reader.readerId) : readerId}`;
        hwModalReaderSub.textContent = `ID: ${readerId} | Provider: ${reader ? reader.providerId : 'Identium'} | RCP Protocol`;

        hardwareModal.classList.add('open');
        switchHwTab('rf');
        await loadHardwareParams();
    };

    window.closeHardwareModal = function () {
        hardwareModal.classList.remove('open');
        currentHwReaderId = null;
    };

    window.switchHwTab = function (tabName) {
        const tabs = ['rf', 'base', 'tags', 'gpio', 'distance'];
        tabs.forEach(t => {
            const btn = document.getElementById(`hw-seg-${t}`);
            const pane = document.getElementById(`hw-pane-${t}`);
            if (btn) btn.classList.toggle('active', t === tabName);
            if (pane) pane.style.display = (t === tabName) ? 'block' : 'none';
        });
    };

    window.loadHardwareParams = async function () {
        if (!currentHwReaderId) return;

        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/settings`);
            if (!res.ok) return;

            const s = await res.json();
            if (s.powerDbm !== undefined && s.powerDbm !== null) {
                hwRfPower.value = s.powerDbm;
                hwPowerVal.textContent = `${s.powerDbm} dBm`;
            }
            if (s.frequencyRegion) {
                hwFrequencyRegion.value = s.frequencyRegion;
            }
            if (s.workMode) {
                hwWorkMode.value = s.workMode;
            }
            if (s.readIntervalMs) {
                hwReadInterval.value = Math.round(s.readIntervalMs / 10);
            }
            if (s.hardwareDedupIntervalSec) {
                hwSameIdInterval.value = s.hardwareDedupIntervalSec;
            }
            if (s.enableTidScan !== undefined && hwEnableTid) {
                hwEnableTid.checked = !!s.enableTidScan;
            }
            if (s.distanceEstimationMethod && hwDistanceMethod) {
                hwDistanceMethod.value = s.distanceEstimationMethod;
            }
            if (s.rssiAtOneMeter != null && hwRssi1m) {
                hwRssi1m.value = s.rssiAtOneMeter;
            }
            if (s.pathLossExponent != null && hwPathLossExp) {
                hwPathLossExp.value = s.pathLossExponent;
            }
            if (s.antennaMask !== undefined && s.antennaMask !== null) {
                const mask = parseInt(s.antennaMask, 10) || 15;
                const ant1 = document.getElementById('hw-ant-1');
                const ant2 = document.getElementById('hw-ant-2');
                const ant3 = document.getElementById('hw-ant-3');
                const ant4 = document.getElementById('hw-ant-4');
                if (ant1) ant1.checked = (mask & 1) !== 0;
                if (ant2) ant2.checked = (mask & 2) !== 0;
                if (ant3) ant3.checked = (mask & 4) !== 0;
                if (ant4) ant4.checked = (mask & 8) !== 0;
            }
            if (s.buzzerEnabled !== undefined) {
                hwBuzzerToggle.checked = !!s.buzzerEnabled;
            }
            if (s.buzzerDurationMs) {
                hwBeepDuration.value = s.buzzerDurationMs.toString();
            }
        } catch (err) {
            console.error('Failed to load hardware settings:', err);
        }
    };

    window.setPathLossPreset = function (nVal, rssi0Val) {
        if (hwPathLossExp) hwPathLossExp.value = nVal;
        if (hwRssi1m) hwRssi1m.value = rssi0Val;
    };

    window.saveDistanceParams = async function () {
        if (!currentHwReaderId) return;

        const method = hwDistanceMethod ? hwDistanceMethod.value : 'RssiPathLoss';
        const rssi0 = hwRssi1m ? parseFloat(hwRssi1m.value) : -50.0;
        const exp = hwPathLossExp ? parseFloat(hwPathLossExp.value) : 2.5;

        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/settings`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    distanceEstimationMethod: method,
                    rssiAtOneMeter: isNaN(rssi0) ? -50.0 : rssi0,
                    pathLossExponent: isNaN(exp) ? 2.5 : exp
                })
            });

            if (res.ok) {
                appendLog(`[Reader ${currentHwReaderId}] Distance model updated: Method=${method}, RSSI@1m=${rssi0}dBm, n=${exp}`);
                alert('Distance Estimation parameters updated successfully!');
                loadConfig();
            } else {
                const err = await res.json();
                alert(`Error saving distance settings: ${err.error}`);
            }
        } catch (err) {
            alert(`Error: ${err.message}`);
        }
    };

    window.saveRfParams = async function () {
        if (!currentHwReaderId) return;

        const power = parseFloat(hwRfPower.value);
        const region = hwFrequencyRegion.value;
        const antMask = (document.getElementById('hw-ant-1').checked ? 1 : 0) |
            (document.getElementById('hw-ant-2').checked ? 2 : 0) |
            (document.getElementById('hw-ant-3').checked ? 4 : 0) |
            (document.getElementById('hw-ant-4').checked ? 8 : 0);

        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/settings`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    powerDbm: power,
                    frequencyRegion: region,
                    antennaMask: antMask > 0 ? antMask : 1
                })
            });

            if (res.ok) {
                appendLog(`[Reader ${currentHwReaderId}] RF Settings updated: Power=${power}dBm, Region=${region}`);
                alert('RF Parameters applied successfully to reader hardware!');
                loadConfig();
            } else {
                const err = await res.json();
                alert(`Error setting RF params: ${err.error}`);
            }
        } catch (err) {
            alert(`Error: ${err.message}`);
        }
    };

    window.saveBaseParams = async function () {
        if (!currentHwReaderId) return;

        const workMode = hwWorkMode.value;
        const readInterval = (parseInt(hwReadInterval.value) || 10) * 10;
        const sameId = parseInt(hwSameIdInterval.value) || 1;
        const enableTid = hwEnableTid ? hwEnableTid.checked : false;

        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/settings`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    workMode: workMode,
                    readIntervalMs: readInterval,
                    hardwareDedupIntervalSec: sameId,
                    enableTidScan: enableTid
                })
            });

            if (res.ok) {
                appendLog(`[Reader ${currentHwReaderId}] Base Settings updated: Mode=${workMode}, Interval=${readInterval}ms, TID=${enableTid ? 'ON' : 'OFF'}`);
                alert('Base Parameters applied successfully to reader hardware!');
                loadConfig();
            } else {
                const err = await res.json();
                alert(`Error setting base params: ${err.error}`);
            }
        } catch (err) {
            alert(`Error: ${err.message}`);
        }
    };

    window.toggleLiveTidScan = async function (enabled) {
        if (!currentHwReaderId) return;
        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/tid-scan`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ enabled: enabled })
            });
            if (res.ok) {
                appendLog(`[Reader ${currentHwReaderId}] TID Scan mode set to ${enabled ? 'ENABLED (ON)' : 'DISABLED (OFF)'}`);
                loadConfig();
            } else {
                const err = await res.json();
                alert(`Failed to set TID scan mode: ${err.error}`);
                if (hwEnableTid) hwEnableTid.checked = !enabled;
            }
        } catch (err) {
            alert(`Error setting TID mode: ${err.message}`);
            if (hwEnableTid) hwEnableTid.checked = !enabled;
        }
    };

    // --- RCP Packet Diagnostics Logger ---
    function logRcpPacket(type, hexPacket) {
        const rcpBody = document.getElementById('rcp-packet-log-body');
        if (!rcpBody) return;

        const timeStr = new Date().toTimeString().split(' ')[0] + '.' + String(Date.now() % 1000).padStart(3, '0');
        const isCmd = type.includes('CMD');
        const color = isCmd ? '#38bdf8' : '#4ade80';

        const row = document.createElement('div');
        row.style.padding = '0.15rem 0';
        row.style.borderBottom = '1px solid rgba(255,255,255,0.05)';
        row.innerHTML = `<span style="color: #64748b;">${timeStr}</span> <span style="color: ${color}; font-weight:700;">[${type}]</span> <span style="color: #f1f5f9;">${hexPacket}</span>`;

        rcpBody.appendChild(row);
        rcpBody.scrollTop = rcpBody.scrollHeight;
    }

    // --- Wiegand & DEC Converter Helper ---
    function computeWiegand(epcHex) {
        if (!epcHex) return { dec: '00000000', hex: '00-00-00', wg: '000,00000' };
        const cleanHex = epcHex.replace(/[^0-9A-Fa-f]/g, '');
        if (cleanHex.length < 6) return { dec: cleanHex, hex: cleanHex, wg: '000,00000' };

        // Extract last 6 hex chars (3 bytes for WG26 standard)
        const last6 = cleanHex.slice(-6);
        const b1 = last6.slice(0, 2);
        const b2 = last6.slice(2, 4);
        const b3 = last6.slice(4, 6);
        const hexFormatted = `${b1}-${b2}-${b3}`.toUpperCase();

        const fullDec = parseInt(last6, 16) || 0;
        const decStr = String(fullDec).padStart(8, '0');

        const facilityCode = parseInt(b1, 16) || 0;
        const cardNum = parseInt(b2 + b3, 16) || 0;
        const wgFormatted = `${String(facilityCode).padStart(3, '0')},${String(cardNum).padStart(5, '0')}`;

        return { dec: decStr, hex: hexFormatted, wg: wgFormatted };
    }

    window.updateWriteNumberBreakdown = function () {
        const epc = writeTagNewEpc ? writeTagNewEpc.value.trim() : '';
        const w = computeWiegand(epc);
        const decEl = document.getElementById('write-dec-display');
        const hexEl = document.getElementById('write-hex-display');
        const wgEl = document.getElementById('write-wg-display');
        if (decEl) decEl.textContent = w.dec;
        if (hexEl) hexEl.textContent = w.hex;
        if (wgEl) wgEl.textContent = w.wg;
    };

    // --- Tag Read & Write Tools ---
    let lastReadEpc = '';

    window.executeSingleRead = async function () {
        if (!currentHwReaderId) return;

        singleReadText.innerHTML = '<span style="color: #38bdf8;">⚡ Scanning RF field for tag...</span>';
        btnCopyReadEpc.style.display = 'none';
        const wgBreakdown = document.getElementById('single-read-wg-breakdown');
        if (wgBreakdown) wgBreakdown.style.display = 'none';

        logRcpPacket('RCP CMD', '7C FF FF EE 00 01 00 EF');

        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/scan/single`, {
                method: 'POST'
            });

            const data = await res.json();
            if (data.tag) {
                lastReadEpc = data.tag.epc;
                const w = computeWiegand(data.tag.epc);

                logRcpPacket('RCP RSP', `CC FF FF EE 00 10 01 2D 0C ${data.tag.epc} 00`);

                singleReadText.innerHTML = `
                    <span style="color: #4ade80; font-weight: 700;">DETECTED TAG:</span>
                    <span style="color: #38bdf8; font-weight: 600; margin-left: 0.5rem;">${data.tag.epc}</span>
                    <span style="color: #94a3b8; margin-left: 0.75rem;">(RSSI: ${data.tag.rssi.toFixed(1)} dBm, Ant: ${data.tag.antennaPort})</span>
                `;
                btnCopyReadEpc.style.display = 'inline-block';

                if (wgBreakdown) {
                    wgBreakdown.style.display = 'block';
                    document.getElementById('read-dec-val').textContent = w.dec;
                    document.getElementById('read-hex-val').textContent = w.hex;
                    document.getElementById('read-wg-val').textContent = w.wg;
                }
            } else {
                logRcpPacket('RCP RSP', 'CC FF FF EE 00 01 00 12 (No tag)');
                singleReadText.innerHTML = '<span style="color: #fbbf24;">No tag detected in RF field. Move tag closer to reader antenna.</span>';
            }
        } catch (err) {
            singleReadText.innerHTML = `<span style="color: #ef4444;">Error reading tag: ${err.message}</span>`;
        }
    };

    window.copyReadEpcToWrite = function () {
        if (lastReadEpc) {
            writeTagNewEpc.value = lastReadEpc;
            updateWriteNumberBreakdown();
            writeTagStatusBox.style.display = 'block';
            writeTagStatusBox.style.background = 'rgba(56, 189, 248, 0.15)';
            writeTagStatusBox.style.color = '#38bdf8';
            writeTagStatusBox.textContent = `Copied EPC ${lastReadEpc} to write tool. You can now modify it and click 'Write Tag EPC'.`;
        }
    };

    window.adjustEpcHex = function (delta) {
        let epc = writeTagNewEpc.value.trim();
        if (!epc) {
            epc = 'E28011700000020B00000001';
            writeTagNewEpc.value = epc;
            updateWriteNumberBreakdown();
            return;
        }

        // Increment the last 4 characters as hex
        if (epc.length >= 4) {
            const prefix = epc.substring(0, epc.length - 4);
            const suffix = epc.substring(epc.length - 4);
            let num = parseInt(suffix, 16) || 0;
            num = Math.max(0, num + delta);
            writeTagNewEpc.value = prefix + num.toString(16).toUpperCase().padStart(4, '0');
            updateWriteNumberBreakdown();
        }
    };

    window.executeWriteTag = async function () {
        if (!currentHwReaderId) return;

        const newEpc = writeTagNewEpc.value.trim();
        const pwd = writeTagPwd.value.trim() || '00000000';

        if (!newEpc) {
            alert('Please enter a new EPC hex string to program.');
            return;
        }

        writeTagStatusBox.style.display = 'block';
        writeTagStatusBox.style.background = 'rgba(56, 189, 248, 0.15)';
        writeTagStatusBox.style.color = '#38bdf8';
        writeTagStatusBox.textContent = `Writing EPC '${newEpc}' to RFID tag in field...`;

        logRcpPacket('RCP CMD', `7C FF FF EC 00 12 ${pwd} 06 ${newEpc} AA`);

        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/write`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    newEpc: newEpc,
                    accessPassword: pwd
                })
            });

            const data = await res.json();
            if (res.ok) {
                logRcpPacket('RCP RSP', 'CC FF FF EC 00 01 00 14 (Write Success)');
                writeTagStatusBox.style.background = 'rgba(34, 197, 94, 0.2)';
                writeTagStatusBox.style.color = '#4ade80';
                writeTagStatusBox.textContent = `✅ Successfully wrote EPC '${newEpc}' to RFID tag!`;
                appendLog(`[Programmer] Programmed EPC ${newEpc} successfully.`);
            } else {
                logRcpPacket('RCP RSP', 'CC FF FF EC 00 01 01 13 (Write Failed)');
                writeTagStatusBox.style.background = 'rgba(239, 68, 68, 0.2)';
                writeTagStatusBox.style.color = '#f87171';
                writeTagStatusBox.textContent = `❌ Write failed: ${data.error}`;
            }
        } catch (err) {
            writeTagStatusBox.style.background = 'rgba(239, 68, 68, 0.2)';
            writeTagStatusBox.style.color = '#f87171';
            writeTagStatusBox.textContent = `❌ Network error: ${err.message}`;
        }
    };

    window.resetReaderHardware = async function () {
        if (!currentHwReaderId) return;
        logRcpPacket('RCP CMD', '7C FF FF 01 00 00 00');
        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/reset`, { method: 'POST' });
            if (res.ok) {
                logRcpPacket('RCP RSP', 'CC FF FF 01 00 01 00 01 (Reset OK)');
                appendLog(`[Reader] System reset on reader '${currentHwReaderId}'.`);
                alert(`Reader '${currentHwReaderId}' reset successfully!`);
            }
        } catch (err) {
            alert(`Reset error: ${err.message}`);
        }
    };

    window.reconnectReaderHardware = async function () {
        if (!currentHwReaderId) return;
        try {
            await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/disconnect`, { method: 'POST' });
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/connect`, { method: 'POST' });
            if (res.ok) {
                appendLog(`[Reader] Reconnected reader '${currentHwReaderId}'.`);
                alert(`Reader '${currentHwReaderId}' reconnected!`);
                await loadSystemHealth();
            }
        } catch (err) {
            alert(`Reconnect error: ${err.message}`);
        }
    };

    // --- Buzzer Control ---

    window.triggerHardwareBeep = async function () {
        if (!currentHwReaderId) return;

        const dur = parseInt(hwBeepDuration.value) || 100;
        try {
            const res = await authFetch(`/api/v1/readers/${encodeURIComponent(currentHwReaderId)}/buzzer`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ durationMs: dur })
            });

            if (res.ok) {
                appendLog(`[Buzzer] Triggered ${dur}ms beep on reader '${currentHwReaderId}'.`);
            }
        } catch (err) {
            console.error('Error triggering buzzer:', err);
        }
    };

    // --- Discovery Modal Elements & Tab Switching ---
    const discoveryModal = document.getElementById('discovery-modal');
    const btnOpenDiscovery = document.getElementById('btn-open-discovery');
    const btnQuickDiscover = document.getElementById('btn-quick-discover');
    const btnCloseDiscoveryModal = document.getElementById('btn-close-discovery-modal');
    const btnCloseDiscoveryFooter = document.getElementById('btn-close-discovery-footer');
    const discoveryTargetSelect = document.getElementById('discovery-target-reader-select');
    const discoveryTargetBadge = document.getElementById('discovery-target-status-badge');

    let discoveryTargetReaderId = null;

    if (btnOpenDiscovery) btnOpenDiscovery.addEventListener('click', () => openDiscoveryModal());
    if (btnQuickDiscover) {
        btnQuickDiscover.addEventListener('click', () => {
            const currentEditId = (modalIsEdit && modalIsEdit.value === "true" && modalOriginalId.value) ? modalOriginalId.value : null;
            readerModal.classList.remove('open');
            openDiscoveryModal(currentEditId);
        });
    }

    function closeDiscoveryModal() {
        if (discoveryModal) discoveryModal.classList.remove('open');
        // If we entered discovery from editing an existing reader, restore the edit modal
        if (discoveryTargetReaderId && discoveryTargetReaderId !== '__NEW__') {
            readerModal.classList.add('open');
        }
    }

    if (btnCloseDiscoveryModal) btnCloseDiscoveryModal.addEventListener('click', closeDiscoveryModal);
    if (btnCloseDiscoveryFooter) btnCloseDiscoveryFooter.addEventListener('click', closeDiscoveryModal);

    if (discoveryTargetSelect) {
        discoveryTargetSelect.addEventListener('change', () => {
            discoveryTargetReaderId = discoveryTargetSelect.value;
            updateDiscoveryButtonsText();
        });
    }

    function updateDiscoveryButtonsText() {
        const isUpdating = discoveryTargetSelect && discoveryTargetSelect.value && discoveryTargetSelect.value !== '__NEW__';
        const targetId = isUpdating ? discoveryTargetSelect.value : null;

        if (discoveryTargetBadge) {
            if (isUpdating) {
                discoveryTargetBadge.textContent = `Update: ${targetId}`;
                discoveryTargetBadge.style.background = 'rgba(234, 179, 8, 0.2)';
                discoveryTargetBadge.style.color = '#facc15';
            } else {
                discoveryTargetBadge.textContent = 'Create New';
                discoveryTargetBadge.style.background = 'rgba(56, 189, 248, 0.2)';
                discoveryTargetBadge.style.color = '#38bdf8';
            }
        }

        const actionText = isUpdating ? `✓ Update ${escapeHtml(targetId)}` : `+ Add Reader`;
        const usbActionText = isUpdating ? `✓ Update ${escapeHtml(targetId)}` : `+ Configure Reader`;

        document.querySelectorAll('.btn-use-lan-device').forEach(btn => {
            btn.textContent = actionText;
            if (isUpdating) {
                btn.classList.remove('btn-primary');
                btn.classList.add('btn-warning');
            } else {
                btn.classList.add('btn-primary');
                btn.classList.remove('btn-warning');
            }
        });

        document.querySelectorAll('.btn-use-usb-device').forEach(btn => {
            btn.textContent = usbActionText;
            if (isUpdating) {
                btn.classList.remove('btn-primary');
                btn.classList.add('btn-warning');
            } else {
                btn.classList.add('btn-primary');
                btn.classList.remove('btn-warning');
            }
        });
    }

    function openDiscoveryModal(targetReaderId = null) {
        // If not explicitly provided, check if user was editing a reader in readerModal
        if (!targetReaderId && modalIsEdit && modalIsEdit.value === "true" && modalOriginalId.value) {
            targetReaderId = modalOriginalId.value;
        }

        discoveryTargetReaderId = targetReaderId;

        // Populate target reader select dropdown
        if (discoveryTargetSelect) {
            discoveryTargetSelect.innerHTML = '<option value="__NEW__">+ Create New Reader Instance</option>';
            if (activeConfig && activeConfig.readers && activeConfig.readers.length > 0) {
                activeConfig.readers.forEach(r => {
                    const opt = document.createElement('option');
                    opt.value = r.readerId;
                    opt.textContent = `Update Existing: ${r.readerId} (${r.brandName || r.providerId})`;
                    discoveryTargetSelect.appendChild(opt);
                });
            }

            if (targetReaderId && targetReaderId !== '__NEW__') {
                discoveryTargetSelect.value = targetReaderId;
            } else {
                discoveryTargetSelect.value = '__NEW__';
            }
        }

        updateDiscoveryButtonsText();
        discoveryModal.classList.add('open');
        switchDiscoveryTab('lan');
        loadSubnetDefaults();
    }

    window.switchDiscoveryTab = function (tabName) {
        const segBtnLan = document.getElementById('seg-btn-lan');
        const segBtnUsb = document.getElementById('seg-btn-usb');
        const tabLan = document.getElementById('discovery-tab-lan');
        const tabUsb = document.getElementById('discovery-tab-usb');

        if (tabName === 'lan') {
            if (segBtnLan) segBtnLan.classList.add('active');
            if (segBtnUsb) segBtnUsb.classList.remove('active');
            if (tabLan) tabLan.style.display = 'block';
            if (tabUsb) tabUsb.style.display = 'none';
        } else {
            if (segBtnLan) segBtnLan.classList.remove('active');
            if (segBtnUsb) segBtnUsb.classList.add('active');
            if (tabLan) tabLan.style.display = 'none';
            if (tabUsb) tabUsb.style.display = 'block';
            scanUsbDevices();
        }
    };

    window.openDiscoveryModal = openDiscoveryModal;
    window.scanUsbDevices = scanUsbDevices;
    window.scanSerialPorts = scanUsbDevices;
    window.scanLanNetwork = scanLanNetwork;

    async function loadSubnetDefaults() {
        const subnetInput = document.getElementById('discovery-subnet');
        try {
            const res = await authFetch('/api/v1/discovery/subnets');
            if (!res.ok) return;
            const data = await res.json();
            const subnets = Array.isArray(data) ? data : (data.subnets || []);
            if (subnets && subnets.length > 0 && subnetInput) {
                subnetInput.value = subnets[0];
            }
        } catch (err) { }
    }

    async function scanUsbDevices() {
        const tbody = document.getElementById('serial-discovery-results-body');
        if (!tbody) return;

        tbody.innerHTML = `
            <tr><td colspan="6" style="text-align: center; color: #38bdf8; padding: 1.5rem;">
                <div class="spinner-inline" style="display:inline-block; vertical-align:middle; margin-right:0.5rem;"></div>
                Scanning connected USB Readers & Virtual COM ports...
            </td></tr>
        `;

        try {
            const res = await authFetch('/api/v1/discovery/usb');
            if (!res.ok) throw new Error('USB scan request failed');
            const data = await res.json();
            const devList = Array.isArray(data) ? data : (data.devices || data.ports || []);

            if (!devList || devList.length === 0) {
                tbody.innerHTML = `
                    <tr class="empty-row">
                        <td colspan="6">No active USB or Serial RFID devices detected. Ensure device USB cable is firmly plugged in.</td>
                    </tr>
                `;
                return;
            }

            tbody.innerHTML = devList.map(d => {
                const isHid = (d.connectionType || '').includes('HID');
                const badgeClass = isHid ? 'badge-hid' : 'badge-vcp';

                return `
                <tr>
                    <td>
                        <div style="font-weight: 600; color: #f8fafc;">${d.deviceName}</div>
                        <div class="font-mono" style="font-size: 0.75rem; color: #64748b;">${d.portOrPath || d.hardwareId || ''}</div>
                    </td>
                    <td><span class="${badgeClass}">${d.connectionType}</span></td>
                    <td><span style="color: #cbd5e1; font-size: 0.85rem;">${d.manufacturer || 'Generic RFID'}</span></td>
                    <td>
                        <span class="${d.isAvailable ? 'badge-success' : 'badge-warning'}">
                            ${d.isAvailable ? 'ACTIVE / READY' : 'IN USE / BUSY'}
                        </span>
                    </td>
                    <td><span class="badge-driver">${d.suggestedProvider}</span></td>
                    <td>
                        <button class="btn btn-primary btn-xs btn-use-usb-device" 
                            data-provider="${d.suggestedProvider}" 
                            data-target="${d.portOrPath || d.deviceName}"
                            data-name="${d.deviceName}"
                            data-type="${d.connectionType}">
                            + Configure Reader
                        </button>
                    </td>
                </tr>
                `;
            }).join('');

            tbody.querySelectorAll('.btn-use-usb-device').forEach(btn => {
                btn.addEventListener('click', () => {
                    const provider = btn.dataset.provider || 'Identium';
                    const target = btn.dataset.target || 'COM3';
                    const name = btn.dataset.name || `${provider} Reader`;
                    applyDiscoveredDevice(provider, target, 115200, name);
                });
            });

            updateDiscoveryButtonsText();

        } catch (err) {
            tbody.innerHTML = `
                <tr class="empty-row"><td colspan="6" style="color: #ef4444;">Failed to query USB devices: ${err.message}</td></tr>
            `;
        }
    }

    function addCustomScanPort() {
        const input = document.getElementById('custom-scan-port');
        if (!input) return;
        const val = input.value.trim();
        if (!val) {
            input.focus();
            return;
        }

        const ports = val.split(/[,\s]+/)
            .map(p => parseInt(p.trim(), 10))
            .filter(p => !isNaN(p) && p > 0 && p <= 65535);

        if (ports.length === 0) {
            alert('Please enter valid port number(s) between 1 and 65535.');
            input.focus();
            return;
        }

        const container = document.getElementById('port-chips-container') || document.querySelector('.port-chips-container');
        if (!container) return;

        ports.forEach(port => {
            const existing = container.querySelector(`input[name="scan-port"][value="${port}"]`);
            if (existing) {
                existing.checked = true;
                const parent = existing.closest('.port-chip');
                if (parent) {
                    parent.style.outline = '2px solid var(--primary)';
                    setTimeout(() => { if (parent) parent.style.outline = ''; }, 1200);
                }
            } else {
                const label = document.createElement('label');
                label.className = 'port-chip custom-added-chip';
                label.innerHTML = `
                    <input type="checkbox" name="scan-port" value="${port}" checked>
                    <span class="port-tag">${port}</span> Custom
                    <button type="button" class="btn-remove-port-chip" title="Remove custom port">&times;</button>
                `;
                const removeBtn = label.querySelector('.btn-remove-port-chip');
                if (removeBtn) {
                    removeBtn.addEventListener('click', (e) => {
                        e.preventDefault();
                        e.stopPropagation();
                        label.remove();
                    });
                }
                container.appendChild(label);
            }
        });

        input.value = '';
    }
    window.addCustomScanPort = addCustomScanPort;

    async function scanLanNetwork() {
        const subnetInput = document.getElementById('discovery-subnet');
        const startIpInput = document.getElementById('discovery-start-ip');
        const endIpInput = document.getElementById('discovery-end-ip');
        const lanResultsBody = document.getElementById('lan-discovery-results-body');
        const progressBox = document.getElementById('lan-scan-progress-box');
        const statusText = document.getElementById('lan-scan-status-text');
        const btnScan = document.getElementById('btn-start-lan-scan');

        const subnet = subnetInput ? subnetInput.value.trim() : '192.168.1';
        const startIp = startIpInput ? parseInt(startIpInput.value) || 1 : 1;
        const endIp = endIpInput ? parseInt(endIpInput.value) || 254 : 254;

        // Gather all checked checkbox ports
        const portSet = new Set(
            Array.from(document.querySelectorAll('input[name="scan-port"]:checked'))
                .map(cb => parseInt(cb.value, 10))
                .filter(p => !isNaN(p) && p > 0 && p <= 65535)
        );

        // Also include any manual ports still in the custom input field
        const customInput = document.getElementById('custom-scan-port');
        if (customInput && customInput.value.trim()) {
            customInput.value.split(/[,\s]+/)
                .map(p => parseInt(p.trim(), 10))
                .filter(p => !isNaN(p) && p > 0 && p <= 65535)
                .forEach(p => portSet.add(p));
        }

        const checkedPorts = Array.from(portSet);

        if (!subnet) {
            alert('Please enter a valid IPv4 subnet prefix (e.g. 192.168.1)');
            return;
        }

        if (checkedPorts.length === 0) {
            alert('Please select or enter at least one target RFID listening port (1-65535).');
            return;
        }

        if (btnScan) btnScan.disabled = true;
        if (progressBox) progressBox.style.display = 'flex';
        if (statusText) statusText.textContent = `Probing ${subnet}.${startIp} - ${subnet}.${endIp} across ports [${checkedPorts.join(', ')}]...`;

        try {
            const res = await authFetch('/api/v1/discovery/lan-scan', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    subnet: subnet,
                    startIp: startIp,
                    endIp: endIp,
                    timeoutMs: 300,
                    targetPorts: checkedPorts
                })
            });

            if (!res.ok) throw new Error('LAN scan request failed');
            const data = await res.json();

            if (!data.devices || data.devices.length === 0) {
                if (lanResultsBody) {
                    lanResultsBody.innerHTML = `
                        <tr class="empty-row">
                            <td colspan="6">No active RFID reader endpoints detected on ${subnet}.0/24 (scanned ${data.totalProbed || 0} ports in ${(data.durationMs / 1000).toFixed(1)}s).</td>
                        </tr>
                    `;
                }
                return;
            }

            if (lanResultsBody) {
                lanResultsBody.innerHTML = data.devices.map(d => `
                    <tr>
                        <td class="font-mono" style="font-weight: 600; color: #38bdf8;">${d.ipAddress}</td>
                        <td class="font-mono">${d.port}</td>
                        <td><span class="status-badge" style="background: rgba(56,189,248,0.2); color:#38bdf8;">${d.protocolName}</span></td>
                        <td><span class="badge-driver">${d.suggestedProvider}</span></td>
                        <td class="font-mono" style="font-size: 0.8rem; color: #4ade80;">${d.responseTimeMs} ms</td>
                        <td>
                            <button class="btn btn-primary btn-xs btn-use-lan-device" 
                                data-provider="${d.suggestedProvider}" 
                                data-ip="${d.ipAddress}" 
                                data-port="${d.port}">
                                + Add Reader
                            </button>
                        </td>
                    </tr>
                `).join('');

                lanResultsBody.querySelectorAll('.btn-use-lan-device').forEach(btn => {
                    btn.addEventListener('click', () => {
                        const provider = btn.dataset.provider;
                        const ip = btn.dataset.ip;
                        const port = parseInt(btn.dataset.port);
                        applyDiscoveredDevice(provider, ip, port, `${provider} Reader (${ip})`);
                    });
                });

                updateDiscoveryButtonsText();
            }

        } catch (err) {
            if (lanResultsBody) {
                lanResultsBody.innerHTML = `
                    <tr class="empty-row"><td colspan="6" style="color: #ef4444;">LAN Scan error: ${err.message}</td></tr>
                `;
            }
        } finally {
            if (btnScan) btnScan.disabled = false;
            if (progressBox) progressBox.style.display = 'none';
        }
    }
    window.scanLanNetwork = scanLanNetwork;
    const btnLanScan = document.getElementById('btn-start-lan-scan');
    if (btnLanScan) {
        btnLanScan.addEventListener('click', scanLanNetwork);
    }

    function applyDiscoveredDevice(provider, hostOrPort, portNum, friendlyName) {
        const targetId = discoveryTargetSelect ? discoveryTargetSelect.value : (discoveryTargetReaderId || '__NEW__');

        if (targetId && targetId !== '__NEW__') {
            // Update existing reader instance
            const existing = (activeConfig && activeConfig.readers) ? activeConfig.readers.find(r => r.readerId === targetId) : null;
            modalIsEdit.value = "true";
            modalOriginalId.value = targetId;
            modalReaderTitle.textContent = `Edit Reader: ${targetId}`;
            modalReaderId.value = targetId;
            modalBrandName.value = (existing && existing.brandName) ? existing.brandName : (friendlyName || `${provider} Reader`);
            modalProviderId.value = provider;
            modalIp.value = hostOrPort;
            modalPort.value = portNum;
            modalRfPower.value = (existing && existing.powerDbm != null) ? existing.powerDbm : 30;
            modalRegion.value = (existing && existing.frequencyRegion) ? existing.frequencyRegion : "US_902_928";
            if (modalEnableTid) modalEnableTid.checked = !!(existing && existing.enableTidScan);
            if (modalDistanceMethod) modalDistanceMethod.value = (existing && existing.distanceEstimationMethod) ? existing.distanceEstimationMethod : "RssiPathLoss";
            if (modalRssi1m) modalRssi1m.value = (existing && existing.rssiAtOneMeter != null) ? existing.rssiAtOneMeter : -50;
            if (modalPathLossExp) modalPathLossExp.value = (existing && existing.pathLossExponent != null) ? existing.pathLossExponent : 2.5;

            appendLog(`[Discovery] Assigned discovered device (${hostOrPort}:${portNum}) to existing reader '${targetId}'. Review settings and click 'Save Reader Configuration'.`);
        } else {
            // Create new reader instance
            const cleanName = hostOrPort.replace(/[^a-zA-Z0-9]/g, '_').substring(0, 16);
            modalIsEdit.value = "false";
            modalOriginalId.value = "";
            modalReaderTitle.textContent = "Configure Reader Instance";
            modalReaderId.value = `${provider}-${cleanName}`;
            modalBrandName.value = friendlyName || `${provider} Reader`;
            modalProviderId.value = provider;
            modalIp.value = hostOrPort;
            modalPort.value = portNum;
            modalRfPower.value = 30;
            modalRegion.value = "US_902_928";
            if (modalEnableTid) modalEnableTid.checked = false; // Default OFF
            if (modalDistanceMethod) modalDistanceMethod.value = "RssiPathLoss";
            if (modalRssi1m) modalRssi1m.value = -50;
            if (modalPathLossExp) modalPathLossExp.value = 2.5;
        }

        discoveryTargetReaderId = null;
        if (discoveryModal) discoveryModal.classList.remove('open');
        readerModal.classList.add('open');
    }

    // --- Reader Configuration Modal Event Listeners ---
    if (btnAddReader) {
        btnAddReader.addEventListener('click', () => {
            discoveryTargetReaderId = null;
            modalIsEdit.value = "false";
            modalOriginalId.value = "";
            modalReaderTitle.textContent = "Configure Reader Instance";
            modalReaderId.value = `Reader-${Date.now().toString().slice(-4)}`;
            modalBrandName.value = "";
            modalProviderId.value = "Identium";
            modalIp.value = "";
            modalPort.value = "6000";
            modalRfPower.value = "30";
            modalRegion.value = "US_902_928";
            if (modalEnableTid) modalEnableTid.checked = false; // Default OFF
            if (modalDistanceMethod) modalDistanceMethod.value = "RssiPathLoss";
            if (modalRssi1m) modalRssi1m.value = -50;
            if (modalPathLossExp) modalPathLossExp.value = 2.5;

            // Reset Cloud inputs
            if (modalCloudApiKey) {
                modalCloudApiKey.value = '';
                modalCloudApiKey.type = 'password';
            }
            if (modalCloudSyncFreq) modalCloudSyncFreq.value = 1000;
            if (modalCloudWarehouse) modalCloudWarehouse.value = '';
            if (modalKeyVerifyFeedback) {
                modalKeyVerifyFeedback.style.display = 'none';
                modalKeyVerifyFeedback.textContent = '';
            }

            readerModal.classList.add('open');
        });
    }

    if (btnCloseModal) {
        btnCloseModal.addEventListener('click', () => readerModal.classList.remove('open'));
    }

    if (btnCancelModal) {
        btnCancelModal.addEventListener('click', () => readerModal.classList.remove('open'));
    }

    if (btnSaveReaderModal) {
        btnSaveReaderModal.addEventListener('click', async () => {
            const isEdit = modalIsEdit.value === "true";
            const originalId = modalOriginalId.value;
            const id = modalReaderId.value.trim() || `Reader-${Date.now()}`;
            const brand = modalBrandName.value.trim() || `${modalProviderId.value} Reader`;
            const provider = modalProviderId.value;
            const ipOrCom = modalIp.value.trim();
            const port = parseInt(modalPort.value) || 6000;
            const power = parseFloat(modalRfPower.value) || 30;
            const region = modalRegion.value || 'US_902_928';
            const enableTid = modalEnableTid ? modalEnableTid.checked : false;
            const distMethod = modalDistanceMethod ? modalDistanceMethod.value : 'RssiPathLoss';
            const rssi1m = modalRssi1m ? parseFloat(modalRssi1m.value) : -50.0;
            const pathLossExp = modalPathLossExp ? parseFloat(modalPathLossExp.value) : 2.5;

            const isIp = /^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$/.test(ipOrCom) || ipOrCom.includes('.local');
            const readerObj = {
                readerId: id,
                providerId: provider,
                brandName: brand,
                ipAddress: (isIp && ipOrCom) ? ipOrCom : null,
                comPort: (!isIp && ipOrCom) ? ipOrCom : null,
                port: port,
                powerDbm: power,
                frequencyRegion: region,
                enableTidScan: enableTid,
                distanceEstimationMethod: distMethod,
                rssiAtOneMeter: isNaN(rssi1m) ? -50.0 : rssi1m,
                pathLossExponent: isNaN(pathLossExp) ? 2.5 : pathLossExp,
                cloudApiKey: modalCloudApiKey && modalCloudApiKey.value.trim() ? modalCloudApiKey.value.trim() : null,
                cloudSyncFrequencyMs: modalCloudSyncFreq ? (parseInt(modalCloudSyncFreq.value) || 1000) : 1000,
                cloudWarehouseId: modalCloudWarehouse && modalCloudWarehouse.value.trim() ? modalCloudWarehouse.value.trim() : null,
                healthCheckIntervalMs: 5000
            };

            try {
                let res;
                if (isEdit && originalId) {
                    res = await authFetch(`/api/v1/config/readers/${encodeURIComponent(originalId)}`, {
                        method: 'PUT',
                        headers: { 'Content-Type': 'application/json' },
                        body: JSON.stringify(readerObj)
                    });
                } else {
                    res = await authFetch('/api/v1/config/readers', {
                        method: 'POST',
                        headers: { 'Content-Type': 'application/json' },
                        body: JSON.stringify(readerObj)
                    });
                }

                if (res.ok) {
                    appendLog(`[Config] Reader '${id}' ${isEdit ? 'updated' : 'added'} successfully.`);
                    readerModal.classList.remove('open');
                    await loadConfig();
                    await loadSystemHealth();
                } else {
                    const err = await res.json();
                    alert(`Failed to save reader: ${err.error}`);
                }
            } catch (err) {
                alert(`Error saving reader: ${err.message}`);
            }
        });
    }

    // --- Cloud Helper Functions & Event Listeners ---
    async function loadCloudStatus() {
        try {
            const res = await authFetch('/api/v1/cloud/status');
            if (!res.ok) return;
            const data = await res.json();
            if (cloudCatalogStatus) {
                const epcCount = data.activeEpcCount || 0;
                cloudCatalogStatus.textContent = `${epcCount} active EPCs cached${data.enableActiveEpcFilter ? ' (Filter Active)' : ''}`;
            }
        } catch (err) {
            console.warn('Failed to load cloud status:', err);
        }
    }

    // Toggle Cloud API Key password visibility
    if (btnToggleKeyVisibility && modalCloudApiKey) {
        btnToggleKeyVisibility.addEventListener('click', () => {
            modalCloudApiKey.type = modalCloudApiKey.type === 'password' ? 'text' : 'password';
        });
    }

    // Verify Reader Cloud API Key
    if (btnVerifyModalKey && modalCloudApiKey && modalKeyVerifyFeedback) {
        btnVerifyModalKey.addEventListener('click', async () => {
            const key = modalCloudApiKey.value.trim();
            if (!key) {
                modalKeyVerifyFeedback.style.display = 'block';
                modalKeyVerifyFeedback.style.color = '#ef4444';
                modalKeyVerifyFeedback.textContent = 'Please enter an API Key first.';
                return;
            }

            modalKeyVerifyFeedback.style.display = 'block';
            modalKeyVerifyFeedback.style.color = '#94a3b8';
            modalKeyVerifyFeedback.textContent = 'Verifying key against cloud endpoint...';

            try {
                const endpoint = cloudBaseUrlInput ? cloudBaseUrlInput.value.trim() : null;
                const res = await authFetch('/api/v1/cloud/test-key', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ apiKey: key, endpointUrl: endpoint })
                });

                const data = await res.json();
                if (res.ok && data.isValid) {
                    modalKeyVerifyFeedback.style.color = '#34d399';
                    modalKeyVerifyFeedback.textContent = `Verified! Connected to: ${data.companyName || 'Garment Store'} (${data.companyAdminId || ''})`;
                } else {
                    modalKeyVerifyFeedback.style.color = '#ef4444';
                    modalKeyVerifyFeedback.textContent = `Verification failed: ${data.message || 'Invalid API Key'}`;
                }
            } catch (err) {
                modalKeyVerifyFeedback.style.color = '#ef4444';
                modalKeyVerifyFeedback.textContent = `Connection error: ${err.message}`;
            }
        });
    }

    // Save Cloud Configuration (Global)
    if (btnSaveCloudConfig && cloudBaseUrlInput && cloudActiveEpcToggle) {
        btnSaveCloudConfig.addEventListener('click', async () => {
            const cloudConfig = {
                enabled: true,
                baseEndpointUrl: cloudBaseUrlInput.value.trim(),
                enableActiveEpcFilter: cloudActiveEpcToggle.checked,
                catalogSyncIntervalMinutes: 5,
                fallbackWarehouseId: "wh_default"
            };

            try {
                const res = await authFetch('/api/v1/cloud/config', {
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify(cloudConfig)
                });

                if (res.ok) {
                    appendLog('[Cloud] Cloud integration settings saved and applied.');
                    alert('Cloud configuration saved successfully!');
                    await loadCloudStatus();
                } else {
                    const err = await res.json();
                    alert(`Failed to save cloud config: ${err.error || 'Server error'}`);
                }
            } catch (err) {
                alert(`Error saving cloud config: ${err.message}`);
            }
        });
    }

    // Ping / Test Global Cloud Endpoint
    if (btnTestCloudEndpoint && cloudBaseUrlInput && cloudTestResultBox) {
        btnTestCloudEndpoint.addEventListener('click', async () => {
            const endpoint = cloudBaseUrlInput.value.trim();
            cloudTestResultBox.style.display = 'block';
            cloudTestResultBox.style.background = 'rgba(15,23,42,0.8)';
            cloudTestResultBox.style.border = '1px solid #334155';
            cloudTestResultBox.style.color = '#94a3b8';
            cloudTestResultBox.textContent = `Testing connection to ${endpoint}...`;

            try {
                // Test endpoint using first configured reader key if present, or /health
                const readerWithKey = activeConfig && activeConfig.readers ? activeConfig.readers.find(r => r.cloudApiKey) : null;
                const testKey = readerWithKey ? readerWithKey.cloudApiKey : "test_ping";

                const res = await authFetch('/api/v1/cloud/test-key', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ apiKey: testKey, endpointUrl: endpoint })
                });

                const data = await res.json();
                if (data.isValid) {
                    cloudTestResultBox.style.color = '#34d399';
                    cloudTestResultBox.style.borderColor = '#059669';
                    cloudTestResultBox.textContent = `Verified! Endpoint is reachable. Connected to: ${data.companyName} (${data.companyAdminId})`;
                } else {
                    cloudTestResultBox.style.color = '#38bdf8';
                    cloudTestResultBox.style.borderColor = '#0284c7';
                    cloudTestResultBox.textContent = `Endpoint is reachable: ${data.message || 'Server responded.'}`;
                }
            } catch (err) {
                cloudTestResultBox.style.color = '#ef4444';
                cloudTestResultBox.style.borderColor = '#dc2626';
                cloudTestResultBox.textContent = `Connection failed: ${err.message}`;
            }
        });
    }

    // Sync Catalog Now
    if (btnCloudSyncCatalog) {
        btnCloudSyncCatalog.addEventListener('click', async () => {
            btnCloudSyncCatalog.disabled = true;
            btnCloudSyncCatalog.textContent = '🔄 Syncing...';

            try {
                const res = await authFetch('/api/v1/cloud/sync-catalog', { method: 'POST' });
                const data = await res.json();

                if (res.ok) {
                    appendLog(`[Cloud] Catalog synced: ${data.activeEpcCount} active tags.`);
                    if (cloudCatalogStatus) {
                        cloudCatalogStatus.textContent = `${data.activeEpcCount} active EPCs cached`;
                    }
                    alert(`Catalog Synced! ${data.activeEpcCount} active product EPCs cached in filter.`);
                } else {
                    alert(`Catalog sync failed: ${data.error || 'Server error'}`);
                }
            } catch (err) {
                alert(`Catalog sync error: ${err.message}`);
            } finally {
                btnCloudSyncCatalog.disabled = false;
                btnCloudSyncCatalog.textContent = '🔄 Sync Catalog Now';
            }
        });
    }
});
