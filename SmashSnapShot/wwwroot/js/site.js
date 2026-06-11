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
    const doneMessage = document.getElementById('done-message');
    const downloadBtn = document.getElementById('download-btn');
    const resetBtn = document.getElementById('reset-btn');
    const errorMessage = document.getElementById('error-message');
    const errorResetBtn = document.getElementById('error-reset-btn');

    let selectedFile = null;
    let connection = null;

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

    // アップロード開始
    startBtn.addEventListener('click', async () => {
        if (!selectedFile) return;

        show(progressSection);
        hide(uploadSection);
        statusMessage.textContent = 'アップロード中...';
        progressBar.style.width = '5%';

        const formData = new FormData();
        formData.append('file', selectedFile);

        let jobId;
        try {
            const res = await fetch('/job/upload', { method: 'POST', body: formData });
            if (!res.ok) {
                const err = await res.json();
                showError(err.error ?? 'アップロードに失敗しました。');
                return;
            }
            const data = await res.json();
            jobId = data.jobId;
        } catch {
            showError('サーバーへの接続に失敗しました。');
            return;
        }

        // SignalR 接続
        connection = new signalR.HubConnectionBuilder()
            .withUrl('/progressHub')
            .withAutomaticReconnect()
            .build();

        connection.on('Progress', handleProgress);

        try {
            await connection.start();
            await connection.invoke('JoinJob', jobId);
        } catch {
            showError('進捗通知の接続に失敗しました。');
        }
    });

    function handleProgress(data) {
        switch (data.status) {
            case 'detecting':
                statusMessage.textContent = data.message;
                progressBar.style.width = '20%';
                break;
            case 'cutting':
                if (data.message) {
                    statusMessage.textContent = data.message;
                    progressBar.style.width = '40%';
                } else {
                    const pct = Math.round((data.current / data.total) * 60) + 40;
                    progressBar.style.width = pct + '%';
                    progressDetail.textContent = `${data.current} / ${data.total} 試合処理済み`;
                }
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
        fileInfo.classList.add('hidden');
        hide(progressSection);
        hide(doneSection);
        hide(errorSection);
        show(uploadSection);
    }

    resetBtn.addEventListener('click', resetApp);
    errorResetBtn.addEventListener('click', resetApp);
})();
