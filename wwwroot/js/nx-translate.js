// =============================================================================
// NEXUS TELECOM — 10-Country Dynamic Language Switcher
// Supports: English, Vietnamese, Chinese, Japanese, Korean, French, German,
//           Spanish, Russian, Thai (persists across all pages via cookie)
// =============================================================================

const NX_LANGUAGES = [
    { code: 'en',    flag: 'gb', name: 'English',      country: 'Global' },
    { code: 'vi',    flag: 'vn', name: 'Tiếng Việt',   country: 'Việt Nam' },
    { code: 'zh-CN', flag: 'cn', name: '中文 (简体)',    country: 'China' },
    { code: 'ja',    flag: 'jp', name: '日本語',        country: 'Japan' },
    { code: 'ko',    flag: 'kr', name: '한국어',        country: 'Korea' },
    { code: 'fr',    flag: 'fr', name: 'Français',     country: 'France' },
    { code: 'de',    flag: 'de', name: 'Deutsch',      country: 'Germany' },
    { code: 'es',    flag: 'es', name: 'Español',      country: 'Spain' },
    { code: 'ru',    flag: 'ru', name: 'Русский',      country: 'Russia' },
    { code: 'th',    flag: 'th', name: 'ภาษาไทย',      country: 'Thailand' }
];

function nxGetCookie(name) {
    const match = document.cookie.match(new RegExp('(^| )' + name + '=([^;]+)'));
    return match ? decodeURIComponent(match[2]) : null;
}

function nxSetGoogTransCookie(langCode) {
    const expires = 'expires=Fri, 31 Dec 2030 23:59:59 GMT';
    const host = window.location.hostname;
    if (!langCode || langCode === 'en') {
        document.cookie = `googtrans=; path=/; expires=Thu, 01 Jan 1970 00:00:00 GMT`;
        document.cookie = `googtrans=; path=/; domain=${host}; expires=Thu, 01 Jan 1970 00:00:00 GMT`;
        document.cookie = `googtrans=/en/en; path=/; ${expires}`;
    } else {
        document.cookie = `googtrans=/en/${langCode}; path=/; ${expires}`;
        document.cookie = `googtrans=/en/${langCode}; path=/; domain=${host}; ${expires}`;
    }
}

function nxGetCurrentLang() {
    const cookieVal = nxGetCookie('googtrans');
    if (cookieVal && cookieVal.startsWith('/en/')) {
        const extracted = cookieVal.replace('/en/', '').trim();
        if (NX_LANGUAGES.some(l => l.code === extracted)) {
            return extracted;
        }
    }
    const stored = localStorage.getItem('nx_lang');
    if (stored && NX_LANGUAGES.some(l => l.code === stored)) {
        return stored;
    }
    return 'en';
}

function nxUpdateSwitcherUI(activeCode) {
    const langObj = NX_LANGUAGES.find(l => l.code === activeCode) || NX_LANGUAGES[0];

    const btnFlag = document.getElementById('nxLangCurrentFlag');
    const btnLabel = document.getElementById('nxLangCurrentLabel');
    if (btnFlag) {
        btnFlag.src = `https://flagcdn.com/w20/${langObj.flag}.png`;
        btnFlag.alt = langObj.name;
    }
    if (btnLabel) {
        btnLabel.textContent = langObj.name;
    }

    document.querySelectorAll('.nx-lang-option').forEach(el => {
        el.classList.toggle('active', el.getAttribute('data-lang') === activeCode);
    });
}

function nxApplyLanguage(langCode) {
    localStorage.setItem('nx_lang', langCode);
    nxSetGoogTransCookie(langCode);
    nxUpdateSwitcherUI(langCode);

    // Close custom dropdown if open
    const menu = document.getElementById('nxLangMenu');
    if (menu) menu.classList.add('d-none');

    if (langCode === 'en') {
        // Reload cleanly so original English DOM is 100% restored without Google Translate spans
        window.location.reload();
        return;
    }

    // Attempt live instant switch via Google Translate hidden select
    const combo = document.querySelector('.goog-te-combo');
    if (combo) {
        combo.value = langCode;
        combo.dispatchEvent(new Event('change'));
    } else {
        window.location.reload();
    }
}

function nxRenderLanguageSwitcher() {
    const container = document.getElementById('nxLangMenuList');
    if (!container) return;

    const currentLang = nxGetCurrentLang();
    container.innerHTML = '';

    NX_LANGUAGES.forEach(lang => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'nx-lang-option notranslate' + (lang.code === currentLang ? ' active' : '');
        btn.setAttribute('data-lang', lang.code);
        btn.innerHTML = `
            <span class="d-flex align-items-center gap-2">
                <img src="https://flagcdn.com/w20/${lang.flag}.png" width="20" height="14" alt="${lang.country}" class="rounded-1 shadow-xs" style="object-fit: cover;" />
                <span class="fw-semibold">${lang.name}</span>
            </span>
            <span class="nx-lang-country">${lang.country}</span>
        `;
        btn.addEventListener('click', () => nxApplyLanguage(lang.code));
        container.appendChild(btn);
    });

    nxUpdateSwitcherUI(currentLang);
}

// Protect technical IDs and brand names from getting distorted
function nxProtectCodes() {
    document.querySelectorAll('.nx-code, .nx-code-violet, code, .nx-brand-orb').forEach(el => {
        el.classList.add('notranslate');
    });
}

// Google Translate official callback (default layout renders .goog-te-combo for instant switching)
window.googleTranslateElementInit = function () {
    new google.translate.TranslateElement({
        pageLanguage: 'en',
        includedLanguages: 'en,vi,zh-CN,ja,ko,fr,de,es,ru,th',
        autoDisplay: false
    }, 'google_translate_element');

    // Sync saved preference if needed
    const saved = nxGetCurrentLang();
    if (saved && saved !== 'en') {
        let attempts = 0;
        const timer = setInterval(() => {
            attempts++;
            const combo = document.querySelector('.goog-te-combo');
            if (combo) {
                if (combo.value !== saved) {
                    combo.value = saved;
                    combo.dispatchEvent(new Event('change'));
                }
                clearInterval(timer);
            } else if (attempts > 25) {
                clearInterval(timer);
            }
        }, 200);
    }
};

document.addEventListener('DOMContentLoaded', function () {
    nxProtectCodes();
    nxRenderLanguageSwitcher();

    const trigger = document.getElementById('nxLangTrigger');
    const menu = document.getElementById('nxLangMenu');
    const wrapper = document.getElementById('nxLangSwitcher');

    trigger?.addEventListener('click', function (e) {
        e.stopPropagation();
        menu?.classList.toggle('d-none');
    });

    document.addEventListener('click', function (e) {
        if (wrapper && !wrapper.contains(e.target)) {
            menu?.classList.add('d-none');
        }
    });

    // Ensure Google Translate top bar never shifts body down
    const observer = new MutationObserver(() => {
        if (document.body.style.top && document.body.style.top !== '0px') {
            document.body.style.top = '0px';
        }
    });
    observer.observe(document.body, { attributes: true, attributeFilter: ['style'] });
});
