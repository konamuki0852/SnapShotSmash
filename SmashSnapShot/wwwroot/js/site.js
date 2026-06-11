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
    const doneMessage = document.getElementById('done-message');
    const downloadBtn = document.getElementById('download-btn');
    const resetBtn = document.getElementById('reset-btn');
    const errorMessage = document.getElementById('error-message');
    const errorResetBtn = document.getElementById('error-reset-btn');

    let selectedFile = null;
    let connection = null;

    // 処理は4ステージ。全体バーは各ステージに重みを割り当てて合成する
    const STAGES = ['upload', 'detecting', 'cutting', 'zipping'];
    const STAGE_WEIGHT = { upload: 25, detecting: 45, cutting: 25, zipping: 5 };
    const STAGE_LABEL = {
        upload: 'アップロード',
        detecting: '試合の切れ目を検出',
        cutting: '試合ごとにカット',
        zipping: 'zipにまとめる'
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
        statusMessage.textContent = 'アップロード中...';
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
            statusMessage.textContent = `アップロード中... ${pct}%`;
            progressDetail.textContent = `${formatSize(e.loaded)} / ${formatSize(e.total)}`;
            renderSteps('upload', pct);
            setOverallProgress('upload', pct);
        };

        xhr.onerror = () => showError('サーバーへの接続に失敗しました。');

        xhr.onload = async () => {
            if (xhr.status !== 200) {
                let msg = 'アップロードに失敗しました。';
                try { msg = JSON.parse(xhr.responseText).error ?? msg; } catch { }
                showError(msg);
                return;
            }
            const { jobId } = JSON.parse(xhr.responseText);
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
                    statusMessage.textContent = `試合ごとにカット中... ${cur} / ${total} 試合`;
                    progressDetail.textContent = '再エンコードなしの高速カットです。';
                }
                renderSteps('cutting', pct);
                setOverallProgress('cutting', pct);
                break;
            }
            case 'zipping':
                statusMessage.textContent = 'ダウンロード用zipを作成中...';
                progressDetail.textContent = 'もう少しで完了します。';
                renderSteps('zipping', null);
                setOverallProgress('zipping', 50);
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

    function showDone(total, url) {
        hide(progressSection);
        show(doneSection);
        doneMessage.textContent = `${total} 試合に分割しました！`;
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
        fileInfo.classList.add('hidden');
        hide(progressSection);
        hide(doneSection);
        hide(errorSection);
        show(uploadSection);
    }

    resetBtn.addEventListener('click', resetApp);
    errorResetBtn.addEventListener('click', resetApp);
})();
