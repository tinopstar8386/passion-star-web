/* ===== PASSION STAR · IDOL BOARD PRO MOTION & CUSTOM DROPDOWN ENGINE ===== */
(function () {
  'use strict';

  // ==================== 1. FLIP "RÚT GỖ" (JENGA) SMOOTH ROW MOTION ====================
  function captureRowRects(containerSelector, attrName) {
    const map = new Map();
    const root = typeof containerSelector === 'string'
      ? document.querySelector(containerSelector)
      : containerSelector;
    if (!root) return map;
    root.querySelectorAll(`tr[${attrName}]`).forEach(tr => {
      const id = tr.getAttribute(attrName);
      if (id) map.set(id, tr.getBoundingClientRect());
    });
    return map;
  }

  function playRowFlip(containerSelector, attrName, firstRects, improvedIdsSet) {
    if (!firstRects || firstRects.size === 0) return;
    const root = typeof containerSelector === 'string'
      ? document.querySelector(containerSelector)
      : containerSelector;
    if (!root) return;

    const movingEls = [];
    root.querySelectorAll(`tr[${attrName}]`).forEach(tr => {
      const id = tr.getAttribute(attrName);
      const first = firstRects.get(id);
      if (!first) return;
      const last = tr.getBoundingClientRect();
      const dx = first.left - last.left;
      const dy = first.top - last.top;
      if (Math.abs(dx) < 1.5 && Math.abs(dy) < 1.5) return;

      const isUp = improvedIdsSet ? improvedIdsSet.has(id) : (dy > 0);
      movingEls.push({ tr, dx, dy, isUp });
    });

    if (!movingEls.length) return;

    // Invert immediately without transition
    movingEls.forEach(({ tr, dx, dy, isUp }) => {
      tr.style.transition = 'none';
      tr.style.transform = `translate3d(${dx}px, ${dy}px, 0)${isUp ? ' scale(1.022)' : ''}`;
      tr.style.willChange = 'transform';
      tr.classList.add(isUp ? 'ps-flip-up' : 'ps-flip-down');
    });

    // Force single layout reflow
    void root.offsetHeight;

    // Play smooth Jenga glide to new position
    requestAnimationFrame(() => {
      movingEls.forEach(({ tr, isUp }) => {
        tr.style.transition = isUp
          ? 'transform 560ms cubic-bezier(0.22, 1, 0.36, 1), box-shadow 560ms ease'
          : 'transform 460ms cubic-bezier(0.22, 1, 0.36, 1)';
        tr.style.transform = 'translate3d(0, 0, 0) scale(1)';

        const cleanup = () => {
          tr.style.transition = '';
          tr.style.transform = '';
          tr.style.willChange = '';
          tr.classList.remove('ps-flip-up', 'ps-flip-down');
        };
        const tm = setTimeout(cleanup, 620);
        tr.addEventListener('transitionend', function onEnd(ev) {
          if (ev.propertyName === 'transform') {
            clearTimeout(tm);
            tr.removeEventListener('transitionend', onEnd);
            cleanup();
          }
        });
      });
    });
  }

  // ==================== 2. PROFESSIONAL CUSTOM DROPDOWN (PS-SELECT) ====================
  let openMenuEl = null;
  let openTriggerEl = null;
  let openNativeSel = null;

  const CARET_SVG = `<svg class="ps-sel-caret" viewBox="0 0 20 20" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M5.5 7.5L10 12l4.5-4.5"/></svg>`;

  function closeOpenMenu() {
    if (openMenuEl) {
      openMenuEl.remove();
      openMenuEl = null;
    }
    if (openTriggerEl) {
      openTriggerEl.classList.remove('open');
      openTriggerEl.setAttribute('aria-expanded', 'false');
      openTriggerEl = null;
    }
    openNativeSel = null;
  }

  function syncTriggerLabel(sel, trigger) {
    const opt = sel.options[sel.selectedIndex];
    const lbl = trigger.querySelector('.ps-sel-label');
    if (lbl) lbl.textContent = opt ? opt.textContent : '';
    if (sel.style.color) trigger.style.color = sel.style.color;
    else trigger.style.color = '';
    trigger.title = sel.title || (opt ? opt.textContent : '');
  }

  function openMenuFor(sel, trigger) {
    if (openNativeSel === sel) {
      closeOpenMenu();
      return;
    }
    closeOpenMenu();

    const menu = document.createElement('div');
    menu.className = 'ps-select-menu';
    menu.setAttribute('role', 'listbox');

    Array.from(sel.options).forEach((opt, idx) => {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'ps-select-opt' + (idx === sel.selectedIndex ? ' selected' : '');
      btn.setAttribute('role', 'option');
      btn.setAttribute('aria-selected', idx === sel.selectedIndex ? 'true' : 'false');
      btn.innerHTML = `<span class="ps-opt-text"></span><span class="ps-opt-check">✓</span>`;
      btn.querySelector('.ps-opt-text').textContent = opt.textContent;
      btn.addEventListener('click', (e) => {
        e.stopPropagation();
        if (sel.selectedIndex !== idx) {
          sel.selectedIndex = idx;
          sel.value = opt.value;
          syncTriggerLabel(sel, trigger);
          sel.dispatchEvent(new Event('change', { bubbles: true }));
        }
        closeOpenMenu();
      });
      menu.appendChild(btn);
    });

    document.body.appendChild(menu);

    // Position smartly relative to trigger
    const rect = trigger.getBoundingClientRect();
    const menuW = Math.max(rect.width, 156);
    menu.style.minWidth = menuW + 'px';
    const menuH = Math.min(260, menu.scrollHeight + 10);
    const spaceBelow = window.innerHeight - rect.bottom - 10;
    const spaceAbove = rect.top - 10;

    let left = rect.left;
    if (left + menuW > window.innerWidth - 8) {
      left = Math.max(8, window.innerWidth - menuW - 8);
    }

    if (spaceBelow < menuH && spaceAbove > spaceBelow) {
      menu.classList.add('flip-up');
      menu.style.top = Math.max(8, rect.top - menuH - 5) + 'px';
    } else {
      menu.style.top = Math.min(window.innerHeight - menuH - 8, rect.bottom + 5) + 'px';
    }
    menu.style.left = left + 'px';

    trigger.classList.add('open');
    trigger.setAttribute('aria-expanded', 'true');
    openMenuEl = menu;
    openTriggerEl = trigger;
    openNativeSel = sel;

    const selItem = menu.querySelector('.ps-select-opt.selected');
    if (selItem) selItem.scrollIntoView({ block: 'nearest' });
  }

  function enhanceSelect(sel) {
    if (!sel || sel.tagName !== 'SELECT' || sel.dataset.psNative === 'true') return;

    // If already wrapped, just resync label
    if (sel._psTrigger && sel._psTrigger.isConnected) {
      syncTriggerLabel(sel, sel._psTrigger);
      return;
    }

    const wrap = document.createElement('div');
    wrap.className = 'ps-select-wrap';

    const trigger = document.createElement('button');
    trigger.type = 'button';
    trigger.className = 'ps-select-trigger';
    trigger.setAttribute('aria-haspopup', 'listbox');
    trigger.setAttribute('aria-expanded', 'false');
    trigger.innerHTML = `<span class="ps-sel-label"></span>${CARET_SVG}`;

    sel.parentNode.insertBefore(wrap, sel);
    wrap.appendChild(sel);
    wrap.appendChild(trigger);
    sel.classList.add('ps-native-select');
    sel._psTrigger = trigger;

    syncTriggerLabel(sel, trigger);

    trigger.addEventListener('click', (e) => {
      e.preventDefault();
      e.stopPropagation();
      openMenuFor(sel, trigger);
    });

    sel.addEventListener('change', () => syncTriggerLabel(sel, trigger));
  }

  function enhanceAllSelects(root = document) {
    root.querySelectorAll('select').forEach(enhanceSelect);
  }

  document.addEventListener('click', (e) => {
    if (openMenuEl && !openMenuEl.contains(e.target) && (!openTriggerEl || !openTriggerEl.contains(e.target))) {
      closeOpenMenu();
    }
  });
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && openMenuEl) closeOpenMenu();
  });
  window.addEventListener('resize', closeOpenMenu);
  window.addEventListener('scroll', closeOpenMenu, true);

  // Auto-enhance dynamically rendered selects
  let mutScheduled = false;
  const observer = new MutationObserver(() => {
    if (mutScheduled) return;
    mutScheduled = true;
    requestAnimationFrame(() => {
      mutScheduled = false;
      enhanceAllSelects(document);
    });
  });

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', () => {
      enhanceAllSelects(document);
      observer.observe(document.body, { childList: true, subtree: true });
    });
  } else {
    enhanceAllSelects(document);
    observer.observe(document.body, { childList: true, subtree: true });
  }

  window.IdolProUI = {
    captureRowRects,
    playRowFlip,
    enhanceAllSelects,
    closeOpenMenu
  };
})();
