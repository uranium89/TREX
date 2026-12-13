// Pre-paint theme preference (served locally, strict-CSP friendly).
// Only the non-sensitive `trex.theme` preference is read from storage.
try {
  var theme = localStorage.getItem('trex.theme');
  if (theme === 'dark') {
    document.documentElement.classList.add('dark');
  }
} catch (e) {
  // Storage unavailable (private mode, etc.): fall back to light.
}
