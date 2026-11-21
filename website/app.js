/* Artk Tools 官网交互 */

// 版本信息由构建脚本写入站点根目录的 latest.json（与下载文件同源）。
// 这里的值只是兜底：直接双击 index.html 时 fetch 读不到文件，就用它。
const FALLBACK_RELEASE = {
  version: '1.2.28',
  setup: '80.04 MB',
  portable: '172.80 MB',
};

const RELEASE = { ...FALLBACK_RELEASE };

const SHOTS = {
  computer: {
    src: 'assets/computer-tools.png',
    alt: 'Artk Tools 电脑工具页面',
    caption: '五大工具卡片自适应排列，窗口越宽列数越多。',
  },
  runtime: {
    src: 'assets/runtime-repair.png',
    alt: 'Artk Tools 运行库修复页面',
    caption: '自动检测缺失的 VC++、.NET 与 DirectX 组件，一键补全。',
  },
  safe: {
    src: 'assets/safe.png',
    alt: 'Artk Tools 系统安全页面',
    caption: '系统激活与 VBS 状态一目了然，需要时可以一键关闭。',
  },
};

function applyRelease() {
  document.querySelectorAll('[data-version]').forEach(el => {
    el.textContent = RELEASE.version;
  });

  document.querySelectorAll('[data-size]').forEach(el => {
    const key = el.getAttribute('data-size');
    if (RELEASE[key]) {
      el.textContent = RELEASE[key];
    }
  });
}

/**
 * 读取构建脚本生成的 latest.json，更新版本号、体积和下载链接。
 * 读不到（本地直接打开文件、还没跑过构建）就继续用兜底值。
 */
async function loadLatest() {
  try {
    const response = await fetch(`latest.json?t=${Date.now()}`, { cache: 'no-store' });
    if (!response.ok) return;

    const data = await response.json();
    if (!data || !data.version) return;

    RELEASE.version = data.version;
    if (data.setup && data.setup.sizeText) RELEASE.setup = data.setup.sizeText;
    if (data.portable && data.portable.sizeText) RELEASE.portable = data.portable.sizeText;

    document.querySelectorAll('[data-download]').forEach(link => {
      const info = data[link.getAttribute('data-download')];
      if (info && info.file) {
        link.href = `downloads/${info.file}`;
      }
    });

    applyRelease();
  } catch (error) {
    // 用兜底值即可
  }
}

function setupHeader() {
  const header = document.querySelector('.site-header');
  const onScroll = () => header.classList.toggle('is-scrolled', window.scrollY > 8);
  onScroll();
  window.addEventListener('scroll', onScroll, { passive: true });
}

function setupNav() {
  const toggle = document.getElementById('navToggle');
  const nav = document.getElementById('nav');
  if (!toggle || !nav) return;

  toggle.addEventListener('click', () => {
    const open = nav.classList.toggle('is-open');
    toggle.setAttribute('aria-expanded', String(open));
  });

  nav.querySelectorAll('a').forEach(link => {
    link.addEventListener('click', () => {
      nav.classList.remove('is-open');
      toggle.setAttribute('aria-expanded', 'false');
    });
  });
}

function setupPreview() {
  const image = document.getElementById('previewImage');
  const caption = document.getElementById('previewCaption');
  const tabs = document.querySelectorAll('.tab[data-shot]');
  if (!image || !caption || tabs.length === 0) return;

  tabs.forEach(tab => {
    tab.addEventListener('click', () => {
      const shot = SHOTS[tab.dataset.shot];
      if (!shot) return;

      tabs.forEach(item => {
        const active = item === tab;
        item.classList.toggle('is-active', active);
        item.setAttribute('aria-selected', String(active));
      });

      image.style.opacity = '0';
      window.setTimeout(() => {
        image.src = shot.src;
        image.alt = shot.alt;
        caption.textContent = shot.caption;
        image.style.opacity = '1';
      }, 140);
    });
  });

  image.style.transition = 'opacity 0.2s ease';
}

function setupReveal() {
  const items = document.querySelectorAll('.reveal');
  if (items.length === 0) return;

  if (!('IntersectionObserver' in window)) {
    items.forEach(item => item.classList.add('is-visible'));
    return;
  }

  const observer = new IntersectionObserver(entries => {
    entries.forEach(entry => {
      if (entry.isIntersecting) {
        entry.target.classList.add('is-visible');
        observer.unobserve(entry.target);
      }
    });
  }, { threshold: 0.12, rootMargin: '0px 0px -40px' });

  items.forEach((item, index) => {
    item.style.transitionDelay = `${Math.min(index % 6, 5) * 45}ms`;
    observer.observe(item);
  });
}

function setupYear() {
  const year = document.getElementById('year');
  if (year) {
    year.textContent = String(new Date().getFullYear());
  }
}

applyRelease();
loadLatest();
setupHeader();
setupNav();
setupPreview();
setupReveal();
setupYear();
