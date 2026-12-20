new MutationObserver(() => {
    const log = document.getElementById("log");
    if (log && log.scrollHeight !== Number(log.dataset.height)) {
        log.scrollTop = log.scrollHeight;
        log.dataset.height = log.scrollHeight;
    }
}).observe(document.body, { childList: true, subtree: true, characterData: true });
