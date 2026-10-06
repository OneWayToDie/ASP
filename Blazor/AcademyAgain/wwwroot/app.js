(() => {
    const originals = new WeakMap();

    const rowMenu = {
        ref: null,
        register(dotNetRef) {
            this.ref = dotNetRef;
        },
        unregister() {
            this.ref = null;
        },
        rowKey(target) {
            if (!target || !target.closest) return null;
            // Строки таблиц (.context-table tr) и карточки-записи ([data-item-key]).
            const el = target.closest('table.context-table tr, [data-item-key]');
            if (!el) return null;
            if (el.hasAttribute('data-item-key')) {
                return el.getAttribute('data-item-key');
            }
            const cell = el.querySelector('[data-item-key]');
            return cell ? cell.getAttribute('data-item-key') : null;
        },
    };

    window.AcademyRowMenu = rowMenu;

    window.AcademySearch = {
        key: 'academySearchHistory',
        getHistory() {
            try {
                const raw = localStorage.getItem(this.key);
                const arr = raw ? JSON.parse(raw) : [];
                return Array.isArray(arr) ? arr.filter((x) => typeof x === 'string' && x.trim()) : [];
            } catch {
                return [];
            }
        },
        setHistory(items) {
            try {
                const clean = Array.isArray(items) ? items.filter((x) => typeof x === 'string' && x.trim()).slice(0, 10) : [];
                localStorage.setItem(this.key, JSON.stringify(clean));
            } catch { /* хранилище недоступно — игнорируем */ }
        },
        clearHistory() {
            try {
                localStorage.removeItem(this.key);
            } catch { /* хранилище недоступно — игнорируем */ }
        },
    };

    window.AcademyTheme = {
        key: 'academyTheme',
        accentKey: 'academyAccent',
        cookieName: 'academy_ui',
        syncCookie() {
            try {
                const accent = this.accent();
                const mode = this.current();
                document.cookie = `${this.cookieName}=${accent}:${mode}; path=/; max-age=31536000; SameSite=Lax`;
            } catch { /* cookie недоступен — localStorage продолжает работать */ }
        },
        current() {
            return document.documentElement.getAttribute('data-theme') === 'light' ? 'light' : 'dark';  
        },
        isLight() {
            return this.current() === 'light';
        },
        set(mode) {
            const value = mode === 'light' ? 'light' : 'dark';
            document.documentElement.setAttribute('data-theme', value);
            try {
                localStorage.setItem(this.key, value);
            } catch { /* хранилище недоступно — игнорируем */ }
            this.syncCookie();
            return value === 'light';
        },
        toggle() {
            return this.set(this.isLight() ? 'dark' : 'light');
        },
        accent() {
            const value = document.documentElement.getAttribute('data-accent');
            return value === 'brand' ? 'classic' : (value || 'classic');
        },
        setAccent(name) {
            const value = name === 'brand' ? 'classic' : name;
            document.documentElement.setAttribute('data-accent', value);
            try {
                localStorage.setItem(this.accentKey, value);
            } catch { /* хранилище недоступно — игнорируем */ }
            this.syncCookie();
            return value;
        },
        applyTheme(accent, isLight) {
            this.set(isLight ? 'light' : 'dark');
            return this.setAccent(accent);
        },
        restore() {
            try {
                if (localStorage.getItem(this.key) === 'light') {
                    document.documentElement.setAttribute('data-theme', 'light');
                } else {
                    document.documentElement.setAttribute('data-theme', 'dark');
                }
                const accent = localStorage.getItem(this.accentKey);
                const names = ['classic', 'mint', 'lavender', 'peach'];
                if (names.indexOf(accent) !== -1) {
                    document.documentElement.setAttribute('data-accent', accent);
                } else {
                    document.documentElement.setAttribute('data-accent', 'classic');
                }
            } catch { /* хранилище недоступно — остаёмся в значениях по умолчанию */ }
            this.syncCookie();
        },
    };

    // Последний выбранный расчётный месяц. Cookie намеренно без httpOnly,
    // как и у темы: значение и пишется, и читается из JS. Значение не
    // кодируется - формат yyyy-MM безопасный, а разбирает его на сервере
    // строгий PayrollService.ParsePeriod, который отсечёт и битое, и чужое.
    window.AcademyPeriod = {
        cookieName: 'academy_payroll_period',
        remember(period) {
            if (!period) return;
            try {
                document.cookie = `${this.cookieName}=${period}; path=/; max-age=31536000; SameSite=Lax`;
            } catch { /* cookie запрещён - выбор месяца держится в текущей сессии */ }
        },
        get() {
            try {
                const match = document.cookie.match(/(?:^|;\s*)academy_payroll_period=([^;]*)/);
                return match ? match[1] : null;
            } catch { return null; }
        },
    };

    window.AcademyScroll = {
        to(id) {
            const el = document.getElementById(id);
            if (el) {
                el.scrollIntoView({ behavior: 'smooth', block: 'start' });
                el.classList.add('profile-flash-active');
                setTimeout(() => el.classList.remove('profile-flash-active'), 1200);
            }
        },
    };

    window.downloadTextFile = function (filename, text) {
        const blob = new Blob([text], { type: 'text/csv;charset=utf-8' });
        downloadBlob(filename, blob);
    };

    window.downloadBase64File = function (filename, base64) {
        const binary = atob(base64);
        const bytes = new Uint8Array(binary.length);
        for (let i = 0; i < binary.length; i++) {
            bytes[i] = binary.charCodeAt(i);
        }
        downloadBlob(filename, new Blob([bytes]));
    };

    function downloadBlob(filename, blob) {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = filename;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }

    document.addEventListener('contextmenu', (event) => {
        if (!rowMenu.ref) return;
        const key = rowMenu.rowKey(event.target);
        if (!key || event.target.closest('.row-menu')) return;
        event.preventDefault();
        rowMenu.ref.invokeMethodAsync('RowContextMenu', key, event.clientX, event.clientY);
    });

    document.addEventListener('click', (event) => {
        if (!rowMenu.ref) return;
        if (event.target.closest('.row-menu, .row-menu-backdrop')) return;
        const key = rowMenu.rowKey(event.target);
        if (key) {
            rowMenu.ref.invokeMethodAsync('RowSelect', key);
        }
    });

    document.addEventListener('click', (event) => {
        const toggle = event.target.closest('[data-toggle-password]');
        if (!toggle) return;
        const input = document.getElementById(toggle.getAttribute('data-toggle-password'));
        if (!input) return;
        event.preventDefault();
        const show = input.type === 'password';
        input.type = show ? 'text' : 'password';
        toggle.classList.toggle('is-visible', show);
        toggle.setAttribute('aria-pressed', show ? 'true' : 'false');
        toggle.setAttribute('aria-label', show ? 'Скрыть пароль' : 'Показать пароль');
    });

    document.addEventListener('change', (event) => {
        const target = event.target;

        if (target && target.type === 'file' && target.getAttribute && target.getAttribute('data-photo-input')) {
            const preview = document.getElementById(target.getAttribute('data-photo-input'));
            if (!preview) return;

            if (!originals.has(preview)) {
                originals.set(preview, preview.getAttribute('src') || '');
            }

            const file = target.files && target.files[0];
            if (file) {
                preview.src = URL.createObjectURL(file);
                preview.style.display = 'inline-block';
            } else {
                preview.src = originals.get(preview) || '';
                preview.style.display = preview.getAttribute('src') ? 'inline-block' : 'none';
            }
            return;
        }

        if (target && target.id === 'removePhoto') {
            const form = target.closest('form');
            const fileInput = form && form.querySelector('input[data-photo-input]');
            const preview = fileInput && document.getElementById(fileInput.getAttribute('data-photo-input'));
            if (!preview) return;

            if (target.checked) {
                preview.src = '';
                preview.style.display = 'none';
            } else if (originals.has(preview)) {
                preview.src = originals.get(preview);
                preview.style.display = originals.get(preview) ? 'inline-block' : 'none';
            }
        }
    });

    document.addEventListener('mousemove', (event) => {
        const page = document.querySelector('[data-notfound]');
        const pupil = page && page.querySelector('.eye-pupil');
        if (!pupil) return;

        const eye = pupil.closest('.eye-eye');
        if (!eye) return;

        const rect = eye.getBoundingClientRect();
        const centerX = rect.left + rect.width / 2;
        const centerY = rect.top + rect.height / 2;

        const dx = event.clientX - centerX;
        const dy = event.clientY - centerY;

        const maxShift = rect.width * 0.16;
        const dist = Math.hypot(dx, dy);
        const factor = dist > 0 ? Math.min(1, maxShift / dist) : 0;

        pupil.style.transform =
            `translate(${dx * factor}px, ${dy * factor}px)`;
    });

    // Enhanced-навигация Blazor синхронизирует атрибуты <html> обратно в серверные дефолты.
    // После каждого клиентского перехода восстанавливаем сохранённую тему и акцент.
    window.addEventListener('blazor:enhancedload', () => {
        window.AcademyTheme.restore();
    });
})();