(() => {
    const dropZone = document.getElementById('drop-zone');
    const fileInput = document.getElementById('file-input');
    const fileInfo = document.getElementById('file-info');
    const fileName = document.getElementById('file-name');
    const startBtn = document.getElementById('start-btn');
    const uploadSection = document.getElementById('upload-section');
    const progressSection = document.getElementById('progress-section');
    const doneSection = document.getElementById('done-section');
    const errorSection = document.getElementById('error-section');
    const statusMessage = document.getElementById('status-message');
    const progressBar = document.getElementById('progress-bar');
    const progressDetail = document.getElementById('progress-detail');
    const stepList = document.getElementById('step-list');
    const reviewSection = document.getElementById('review-section');
    const segmentGrid = document.getElementById('segment-grid');
    const selectedCount = document.getElementById('selected-count');
    const finalizeBtn = document.getElementById('finalize-btn');
    const doneMessage = document.getElementById('done-message');
    const downloadBtn = document.getElementById('download-btn');
    const resetBtn = document.getElementById('reset-btn');
    const errorMessage = document.getElementById('error-message');
    const errorResetBtn = document.getElementById('error-reset-btn');

    let selectedFile = null;
    let connection = null;
    let currentJobId = null;

    // 処理は4ステージ。全体バーは各ステージに重みを割り当てて合成する
    const STAGES = ['upload', 'detecting', 'cutting', 'thumbnails'];
    const STAGE_WEIGHT = { upload: 25, detecting: 45, cutting: 20, thumbnails: 10 };
    const STAGE_LABEL = {
        upload: '動画の読み込み',
        detecting: 'シーンの切れ目を検出',
        cutting: 'シーンごとにカット',
        thumbnails: 'プレビューを生成'
    };

    // ドラッグ&ドロップ
    dropZone.addEventListener('dragover', e => { e.preventDefault(); dropZone.classList.add('drag-over'); });
    dropZone.addEventListener('dragleave', () => dropZone.classList.remove('drag-over'));
    dropZone.addEventListener('drop', e => {
        e.preventDefault();
        dropZone.classList.remove('drag-over');
        const f = e.dataTransfer.files[0];
        if (f) setFile(f);
    });
    dropZone.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') fileInput.click(); });
    fileInput.addEventListener('change', () => { if (fileInput.files[0]) setFile(fileInput.files[0]); });

    function setFile(file) {
        selectedFile = file;
        fileName.textContent = `${file.name} (${formatSize(file.size)})`;
        fileInfo.classList.remove('hidden');
    }

    function formatSize(bytes) {
        if (bytes >= 1073741824) return (bytes / 1073741824).toFixed(1) + ' GB';
        if (bytes >= 1048576) return (bytes / 1048576).toFixed(1) + ' MB';
        return (bytes / 1024).toFixed(0) + ' KB';
    }

    function renderSteps(activeStage, donePercentInStage) {
        stepList.innerHTML = '';
        let reached = true;
        for (const stage of STAGES) {
            const li = document.createElement('li');
            let mark;
            if (stage === activeStage) {
                mark = '▶';
                li.className = 'step-active';
                reached = false;
            } else if (reached) {
                mark = '✔';
                li.className = 'step-done';
            } else {
                mark = '・';
                li.className = 'step-pending';
            }
            li.textContent = `${mark} ${STAGE_LABEL[stage]}`;
            if (stage === activeStage && donePercentInStage != null)
                li.textContent += ` (${donePercentInStage}%)`;
            stepList.appendChild(li);
        }
    }

    function setOverallProgress(stage, percentInStage) {
        let total = 0;
        for (const s of STAGES) {
            if (s === stage) {
                total += STAGE_WEIGHT[s] * (percentInStage / 100);
                break;
            }
            total += STAGE_WEIGHT[s];
        }
        progressBar.style.width = Math.round(total) + '%';
    }

    // アップロード開始
    startBtn.addEventListener('click', async () => {
        if (!selectedFile) return;

        show(progressSection);
        hide(uploadSection);
        statusMessage.textContent = '動画を読み込み中...';
        renderSteps('upload', 0);
        setOverallProgress('upload', 0);

        const formData = new FormData();
        formData.append('file', selectedFile);

        // XHRで実際のアップロード進捗を表示する（fetchでは取れない）
        const xhr = new XMLHttpRequest();
        xhr.open('POST', '/job/upload');

        xhr.upload.onprogress = e => {
            if (!e.lengthComputable) return;
            const pct = Math.round((e.loaded / e.total) * 100);
            statusMessage.textContent = `動画を読み込み中... ${pct}%`;
            progressDetail.textContent = `${formatSize(e.loaded)} / ${formatSize(e.total)}（このPC内での転送です。インターネット通信は発生しません）`;
            renderSteps('upload', pct);
            setOverallProgress('upload', pct);
        };

        xhr.onerror = () => showError('サーバーへの接続に失敗しました。');

        xhr.onload = async () => {
            if (xhr.status !== 200) {
                let msg = '動画の読み込みに失敗しました。';
                try { msg = JSON.parse(xhr.responseText).error ?? msg; } catch { }
                showError(msg);
                return;
            }
            const { jobId } = JSON.parse(xhr.responseText);
            currentJobId = jobId;
            progressDetail.textContent = '';
            await connectSignalR(jobId);
        };

        xhr.send(formData);
    });

    async function connectSignalR(jobId) {
        connection = new signalR.HubConnectionBuilder()
            .withUrl('/progressHub')
            .withAutomaticReconnect()
            .build();

        connection.on('Progress', handleProgress);

        try {
            await connection.start();
            await connection.invoke('JoinJob', jobId);
            statusMessage.textContent = 'サーバーで処理を開始しました...';
        } catch {
            showError('進捗通知の接続に失敗しました。');
        }
    }

    function handleProgress(data) {
        switch (data.status) {
            case 'detecting': {
                const pct = data.percent ?? 0;
                statusMessage.textContent = `試合の切れ目を検出中... ${pct}%`;
                progressDetail.textContent = '動画全体をスキャンしています。動画の長さに応じて数分かかります。';
                renderSteps('detecting', pct);
                setOverallProgress('detecting', pct);
                break;
            }
            case 'cutting': {
                if (data.message) statusMessage.textContent = data.message;
                const cur = data.current ?? 0;
                const total = data.total ?? 1;
                const pct = Math.round((cur / total) * 100);
                if (cur > 0) {
                    statusMessage.textContent = `シーンごとにカット中... ${cur} / ${total} シーン`;
                    progressDetail.textContent = '再エンコードなしの高速カットです。';
                }
                renderSteps('cutting', pct);
                setOverallProgress('cutting', pct);
                break;
            }
            case 'thumbnails':
                statusMessage.textContent = 'プレビューを生成中...';
                progressDetail.textContent = 'まもなくシーン選択画面が表示されます。';
                renderSteps('thumbnails', null);
                setOverallProgress('thumbnails', 50);
                break;
            case 'review':
                progressBar.style.width = '100%';
                showReview(data.segments);
                break;
            case 'zipping':
                hide(reviewSection);
                show(progressSection);
                statusMessage.textContent = 'ダウンロード用zipを作成中...';
                progressDetail.textContent = 'もう少しで完了します。';
                stepList.innerHTML = '';
                progressBar.style.width = '80%';
                break;
            case 'done':
                progressBar.style.width = '100%';
                connection?.stop();
                showDone(data.total, data.downloadUrl);
                break;
            case 'error':
                connection?.stop();
                showError(data.message);
                break;
        }
    }

    function formatDuration(sec) {
        const m = Math.floor(sec / 60);
        const s = sec % 60;
        return `${m}分${String(s).padStart(2, '0')}秒`;
    }

    function showReview(segments) {
        hide(progressSection);
        show(reviewSection);
        segmentGrid.innerHTML = '';

        for (const seg of segments) {
            const card = document.createElement('label');
            card.className = 'segment-card' + (seg.preselected ? ' selected' : '');
            card.innerHTML = `
                <input type="checkbox" data-index="${seg.index}" ${seg.preselected ? 'checked' : ''} />
                <img src="${seg.thumbUrl}" alt="シーン ${seg.index + 1}" loading="lazy" />
                <div class="segment-meta">
                    <span class="segment-no">シーン ${seg.index + 1}</span>
                    <span class="segment-dur">${formatDuration(seg.durationSec)}</span>
                </div>`;
            const cb = card.querySelector('input');
            cb.addEventListener('change', () => {
                card.classList.toggle('selected', cb.checked);
                updateSelectedCount();
            });
            segmentGrid.appendChild(card);
        }
        updateSelectedCount();
    }

    function updateSelectedCount() {
        const n = segmentGrid.querySelectorAll('input:checked').length;
        selectedCount.textContent = `${n} 件選択中`;
        finalizeBtn.disabled = n === 0;
    }

    finalizeBtn.addEventListener('click', async () => {
        const selected = [...segmentGrid.querySelectorAll('input:checked')]
            .map(cb => parseInt(cb.dataset.index, 10));
        if (selected.length === 0) return;

        finalizeBtn.disabled = true;
        try {
            const res = await fetch(`/job/finalize/${currentJobId}`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(selected)
            });
            if (!res.ok) {
                let msg = '保存処理の開始に失敗しました。';
                try { msg = (await res.json()).error ?? msg; } catch { }
                showError(msg);
            }
            // 以降の進捗は SignalR の zipping → done で受け取る
        } catch {
            showError('サーバーへの接続に失敗しました。');
        } finally {
            finalizeBtn.disabled = false;
        }
    });

    function showDone(total, url) {
        hide(progressSection);
        show(doneSection);
        doneMessage.textContent = `選んだ ${total} 試合を保存しました！`;
        downloadBtn.href = url;
    }

    function showError(msg) {
        hide(progressSection);
        show(errorSection);
        errorMessage.textContent = msg;
    }

    function show(el) { el.classList.remove('hidden'); }
    function hide(el) { el.classList.add('hidden'); }

    function resetApp() {
        selectedFile = null;
        fileInput.value = '';
        fileName.textContent = '';
        progressBar.style.width = '0%';
        progressDetail.textContent = '';
        stepList.innerHTML = '';
        segmentGrid.innerHTML = '';
        currentJobId = null;
        fileInfo.classList.add('hidden');
        hide(reviewSection);
        hide(progressSection);
        hide(doneSection);
        hide(errorSection);
        show(uploadSection);
    }

    resetBtn.addEventListener('click', resetApp);
    errorResetBtn.addEventListener('click', resetApp);
})();
