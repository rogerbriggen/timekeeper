export function watch(app) {
    const resumed = () => app.invokeMethodAsync('OnResumed');
    document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'visible') {
            resumed();
        }
    });
    window.addEventListener('online', resumed);
    window.timekeeperUpdate?.onAvailable(() => app.invokeMethodAsync('OnUpdateAvailable'));
}

export const languages = () => (navigator.languages?.length ? navigator.languages : [navigator.language]).join(',');

export function setLanguage(language) {
    document.documentElement.lang = language;
}

export const applyUpdate = () => window.timekeeperUpdate?.apply();

export const reload = () => location.reload();

function isInstalledIosApp() {
    const ios = /iPad|iPhone|iPod/.test(navigator.userAgent)
        || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
    return ios && (navigator.standalone === true || matchMedia('(display-mode: standalone)').matches);
}

// Returns false if the user has closed the share sheet without choosing anything. A download cannot report that.
export async function saveFile(name, type, content) {
    const blob = new Blob([content], { type });

    // A download does not work well in an installed iOS app, the share sheet does.
    if (isInstalledIosApp() && navigator.canShare) {
        const files = [new File([blob], name, { type })];
        if (navigator.canShare({ files })) {
            try {
                await navigator.share({ files });
                return true;
            } catch (error) {
                if (error.name === 'AbortError') {
                    return false;
                }
            }
        }
    }

    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = name;
    document.body.append(link);
    link.click();
    link.remove();

    // The download may start after the click has returned.
    setTimeout(() => URL.revokeObjectURL(url), 60_000);
    return true;
}

export const copyText = text => navigator.clipboard.writeText(text);

export function showModal(dialog) {
    if (dialog.isConnected && !dialog.open) {
        dialog.showModal();
    }
}

export function closeModal(dialog) {
    dialog?.close?.();
}

document.addEventListener('click', event => {
    if (event.target.closest?.('#blazor-error-ui .dismiss')) {
        document.getElementById('blazor-error-ui').style.display = 'none';
    }
});
