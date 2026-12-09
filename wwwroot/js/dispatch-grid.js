/**
 * O.S. Auto Repair — 5-Bay Dispatch Grid Interactions (Milestone 4)
 * Handles right-edge pointer drag resizing with cascade overlap feedback
 * and cross-day Ctrl+C / Ctrl+V copy-paste via sessionStorage.
 */
(function () {
    const CLIPBOARD_STORAGE_KEY = 'osautorepair_copied_appointment';

    let selectedAppointmentId = null;
    let hoveredSlotCell = null;
    let activeResizeState = null;

    function getAntiForgeryToken() {
        return document.querySelector('#drawerUpdateForm input[name="__RequestVerificationToken"]')?.value || '';
    }

    function showGridToast(message, type = 'success') {
        const toastEl = document.getElementById('gridInteractionToast');
        if (!toastEl) return;

        toastEl.textContent = message;
        toastEl.className = `alert alert-${type} py-2 small mb-3`;
    }

    function getCopiedAppointment() {
        try {
            const raw = sessionStorage.getItem(CLIPBOARD_STORAGE_KEY);
            return raw ? JSON.parse(raw) : null;
        } catch {
            return null;
        }
    }

    function setCopiedAppointment(payload) {
        sessionStorage.setItem(CLIPBOARD_STORAGE_KEY, JSON.stringify(payload));
        renderClipboardBanner();
    }

    function clearCopiedAppointment() {
        sessionStorage.removeItem(CLIPBOARD_STORAGE_KEY);
        renderClipboardBanner();
    }

    function renderClipboardBanner() {
        const banner = document.getElementById('clipboardStatusBanner');
        const label = document.getElementById('clipboardStatusText');
        if (!banner || !label) return;

        const copied = getCopiedAppointment();
        if (!copied) {
            banner.classList.add('d-none');
            return;
        }

        label.textContent = `Copied: ${copied.customerName} (${copied.categoryName}, ${copied.durationHours} hr${copied.durationHours === 1 ? '' : 's'}) — Hover a bay slot on any date and press Ctrl+V (or right-click a cell) to paste.`;
        banner.classList.remove('d-none');
    }

    function selectAppointmentBlock(appointmentId) {
        selectedAppointmentId = appointmentId;
        document.querySelectorAll('.appointment-block').forEach(el => {
            const id = parseInt(el.dataset.appointmentId, 10);
            el.classList.toggle('is-selected', id === appointmentId);
        });
    }

    function copyAppointmentFromBlock(block) {
        if (!block) return;
        const appointmentId = parseInt(block.dataset.appointmentId, 10);
        const customerName = block.dataset.customerName || `Appointment #${appointmentId}`;
        const categoryName = block.dataset.categoryName || 'Service';
        const durationHours = parseInt(block.dataset.duration, 10) || 1;

        selectAppointmentBlock(appointmentId);
        setCopiedAppointment({
            appointmentId,
            customerName,
            categoryName,
            durationHours
        });
        showGridToast(`Copied ${customerName} (#${appointmentId}) to clipboard. Navigate to any date and press Ctrl+V on an open slot.`, 'info');
    }

    async function pasteAppointmentToSlot(slotCell) {
        const copied = getCopiedAppointment();
        if (!copied || !slotCell) return;

        const grid = document.getElementById('dispatchGrid');
        const targetDate = grid?.dataset.selectedDate;
        const targetBayNumber = parseInt(slotCell.dataset.bay, 10);
        const targetStartHour = parseInt(slotCell.dataset.hour, 10);

        if (!targetDate || !targetBayNumber || !targetStartHour) return;

        try {
            const response = await fetch('/Dispatch/PasteAppointment', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': getAntiForgeryToken()
                },
                body: JSON.stringify({
                    sourceAppointmentId: copied.appointmentId,
                    targetDate: targetDate,
                    targetBayNumber: targetBayNumber,
                    targetStartHour: targetStartHour
                })
            });

            const result = await response.json();
            if (!response.ok || !result.success) {
                throw new Error(result.message || 'Could not paste appointment here.');
            }

            window.location.reload();
        } catch (err) {
            showGridToast(err.message || 'Error pasting appointment.', 'danger');
        }
    }

    async function commitAppointmentResize(appointmentId, newDurationHours) {
        try {
            const response = await fetch('/Dispatch/ResizeAppointment', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': getAntiForgeryToken()
                },
                body: JSON.stringify({
                    appointmentId: appointmentId,
                    newDurationHours: newDurationHours
                })
            });

            const result = await response.json();
            if (!response.ok || !result.success) {
                throw new Error(result.message || 'Unable to resize appointment.');
            }

            if (result.bumped && result.bumped.length > 0) {
                sessionStorage.setItem('osautorepair_last_toast', result.message);
            }

            window.location.reload();
        } catch (err) {
            alert(err.message || 'Error resizing appointment.');
            window.location.reload();
        }
    }

    function initRightEdgeResize() {
        const grid = document.getElementById('dispatchGrid');
        if (!grid) return;

        document.querySelectorAll('.resize-handle').forEach(handle => {
            handle.addEventListener('pointerdown', (e) => {
                e.preventDefault();
                e.stopPropagation();

                const block = handle.closest('.appointment-block');
                if (!block) return;

                const appointmentId = parseInt(block.dataset.appointmentId, 10);
                const startHour = parseInt(block.dataset.startHour, 10);
                const originalDuration = parseInt(block.dataset.duration, 10);
                const startCol = startHour - 9 + 2;
                const maxSpan = Math.min(8, 17 - startHour);

                const rect = block.getBoundingClientRect();
                const colWidth = rect.width / originalDuration;

                activeResizeState = {
                    block,
                    appointmentId,
                    startCol,
                    originalDuration,
                    currentDuration: originalDuration,
                    maxSpan,
                    startX: e.clientX,
                    colWidth
                };

                block.classList.add('is-resizing');
                handle.setPointerCapture(e.pointerId);
            });

            handle.addEventListener('pointermove', (e) => {
                if (!activeResizeState) return;
                const deltaX = e.clientX - activeResizeState.startX;
                const deltaCols = Math.round(deltaX / activeResizeState.colWidth);
                const candidateDuration = Math.min(
                    activeResizeState.maxSpan,
                    Math.max(1, activeResizeState.originalDuration + deltaCols)
                );

                if (candidateDuration !== activeResizeState.currentDuration) {
                    activeResizeState.currentDuration = candidateDuration;
                    activeResizeState.block.style.gridColumn = `${activeResizeState.startCol} / span ${candidateDuration}`;
                }
            });

            handle.addEventListener('pointerup', async () => {
                if (!activeResizeState) return;
                const state = activeResizeState;
                activeResizeState = null;
                state.block.classList.remove('is-resizing');

                state.block.dataset.justResized = 'true';
                setTimeout(() => delete state.block.dataset.justResized, 200);

                if (state.currentDuration !== state.originalDuration) {
                    await commitAppointmentResize(state.appointmentId, state.currentDuration);
                }
            });

            handle.addEventListener('click', (e) => {
                e.preventDefault();
                e.stopPropagation();
            });
        });
    }

    function initCopyPasteAndSelection() {
        document.querySelectorAll('.appointment-block').forEach(block => {
            block.addEventListener('click', () => {
                const id = parseInt(block.dataset.appointmentId, 10);
                selectAppointmentBlock(id);
            });
        });

        document.querySelectorAll('.grid-slot-cell').forEach(cell => {
            cell.addEventListener('mouseenter', () => {
                hoveredSlotCell = cell;
                if (getCopiedAppointment()) {
                    cell.classList.add('paste-target-hover');
                }
            });

            cell.addEventListener('mouseleave', () => {
                cell.classList.remove('paste-target-hover');
                if (hoveredSlotCell === cell) {
                    hoveredSlotCell = null;
                }
            });
        });

        document.addEventListener('keydown', async (e) => {
            const tag = document.activeElement?.tagName;
            if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') {
                return;
            }

            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'c') {
                if (selectedAppointmentId) {
                    const block = document.querySelector(`.appointment-block[data-appointment-id="${selectedAppointmentId}"]`);
                    if (block) {
                        e.preventDefault();
                        copyAppointmentFromBlock(block);
                    }
                }
            }

            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'v') {
                if (getCopiedAppointment() && hoveredSlotCell) {
                    e.preventDefault();
                    await pasteAppointmentToSlot(hoveredSlotCell);
                }
            }
        });

        document.getElementById('clearClipboardBtn')?.addEventListener('click', clearCopiedAppointment);
    }

    window.DispatchGridInteractions = {
        copyAppointmentById: function (appointmentId) {
            const block = document.querySelector(`.appointment-block[data-appointment-id="${appointmentId}"]`);
            if (block) {
                copyAppointmentFromBlock(block);
            }
        },
        pasteToSlot: pasteAppointmentToSlot,
        hasCopiedAppointment: function () {
            return !!getCopiedAppointment();
        }
    };

    document.addEventListener('DOMContentLoaded', () => {
        renderClipboardBanner();

        const savedToast = sessionStorage.getItem('osautorepair_last_toast');
        if (savedToast) {
            sessionStorage.removeItem('osautorepair_last_toast');
            showGridToast(savedToast, 'warning');
        }

        initRightEdgeResize();
        initCopyPasteAndSelection();
    });
})();
