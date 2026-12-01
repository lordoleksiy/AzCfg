// Column resizing for KeyTreeGrid: a pointer drag on a header's .az-keytree-resize handle. While dragging, the grid template
// (--az-keytree-cols) is rebuilt from the header cells' data-track with the dragged track in px; at drag end the width goes to
// .NET (ResizeColumnAsync), which clamps, saves and re-renders. Same-origin module, no inline script (CSP-safe).
export function attach(grid, dotnet) {
    const onPointerDown = event => {
        const handle = event.target.closest('.az-keytree-resize');
        if (!handle || event.button !== 0 || !grid.contains(handle)) {
            return;
        }

        const cell = handle.parentElement;
        const cells = [...cell.parentElement.children];
        const index = cells.indexOf(cell);
        const tracks = cells.map(c => c.dataset.track);
        const min = Number(handle.dataset.min) || 80;
        const startX = event.clientX;
        const startWidth = Math.round(cell.getBoundingClientRect().width);
        let width = startWidth;

        event.preventDefault();
        handle.setPointerCapture(event.pointerId);
        grid.classList.add('resizing');

        const onMove = e => {
            width = Math.max(min, Math.round(startWidth + e.clientX - startX));
            tracks[index] = `${width}px`;
            grid.style.setProperty('--az-keytree-cols', tracks.join(' '));
        };
        const onEnd = () => {
            handle.removeEventListener('pointermove', onMove);
            handle.removeEventListener('pointerup', onEnd);
            handle.removeEventListener('pointercancel', onEnd);
            grid.classList.remove('resizing');
            if (width !== startWidth) {
                dotnet.invokeMethodAsync('ResizeColumnAsync', handle.dataset.column, width);
            }
        };

        handle.addEventListener('pointermove', onMove);
        handle.addEventListener('pointerup', onEnd);
        handle.addEventListener('pointercancel', onEnd);
    };

    grid.addEventListener('pointerdown', onPointerDown);
    return {
        dispose: () => grid.removeEventListener('pointerdown', onPointerDown),
    };
}
