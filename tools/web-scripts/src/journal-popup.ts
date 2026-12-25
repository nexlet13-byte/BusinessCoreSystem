// 仕訳番号を押すと、画面を移らずに仕訳の内容を表示する。
(function () {
    'use strict';
    const modalElement = document.getElementById('journalModal');
    if (!modalElement) {
        return;
    }
    const body = modalElement.querySelector('.modal-body')!;

    /**
     * 仕訳番号のリンクを押したら、内容を読み込んでモーダルに表示する。
     * @param event - クリックのイベント。
     */
    async function onClick(event: MouseEvent): Promise<void> {
        const link = (event.target as Element).closest<HTMLAnchorElement>('a.js-journal');
        // Ctrl などを押した場合は、ブラウザーの通常の動き（別のタブで開くなど）にする。
        if (!link || event.ctrlKey || event.metaKey || event.shiftKey) {
            return;
        }
        event.preventDefault();
        body.textContent = '読み込み中…';
        bootstrap.Modal.getOrCreateInstance(modalElement!).show();
        try {
            const response = await fetch(link.href, { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            if (!response.ok) {
                throw new Error(response.statusText);
            }
            // サーバーの Razor がエスケープした部分ビューを差し込む。
            body.innerHTML = await response.text();
        } catch {
            body.textContent = '仕訳を読み込めませんでした。';
        }
    }

    document.addEventListener('click', function (event) {
        void onClick(event);
    });
})();
