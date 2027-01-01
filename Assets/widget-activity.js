(() => {
  if (window.tstActivityReady) return;
  window.tstActivityReady = true;
  let obsVisible = true;
  function update() {
    const visible = obsVisible && !document.hidden;
    const changed = window.tstSourceVisible !== visible;
    window.tstSourceVisible = visible;
    document.documentElement.classList.toggle('tst-inactive', !visible);
    if (changed) window.dispatchEvent(new CustomEvent('tstvisibilitychange', {detail: {visible}}));
  }
  window.addEventListener('obsSourceVisibleChanged', event => {
    try {
      const detail = typeof event.detail === 'string' ? JSON.parse(event.detail) : event.detail;
      if (typeof detail?.visible !== 'boolean') return;
      obsVisible = detail.visible;
      update();
    } catch (_) { }
  });
  document.addEventListener('visibilitychange', update);
  update();
})();
