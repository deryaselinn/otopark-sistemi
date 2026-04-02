document.addEventListener('DOMContentLoaded', () => {
    // Navigasyon Etkileşimi
    const navItems = document.querySelectorAll('.nav-item');
    navItems.forEach(item => {
        item.addEventListener('click', (e) => {
            if (!item.href.includes('.html')) e.preventDefault();
            document.querySelector('.nav-item.active').classList.remove('active');
            e.currentTarget.classList.add('active');
        });
    });

    // Buton Dinamiği
    const buttons = document.querySelectorAll('.btn');
    buttons.forEach(btn => {
        btn.addEventListener('mousedown', () => btn.style.transform = 'scale(0.95)');
        btn.addEventListener('mouseup', () => btn.style.transform = 'translateY(-2px)');
        btn.addEventListener('mouseleave', () => btn.style.transform = '');
    });

    // API'den Veri Çekme (Sadece Ana Ekranda)
    if (window.location.pathname.includes('index.html') || window.location.pathname === '/' || window.location.pathname === '') {
        fetchDashboardData();
    }

    // Bildirim ve Admin Açılır Menüleri (Dropdown)
    setupDropdowns();
});

function setupDropdowns() {
    if (!document.querySelector('.notification-btn')) return;

    const styles = `<style>
    .dropdown-menu { display: none; position: absolute; right: 40px; top: 70px; background: rgba(30, 41, 59, 0.95); backdrop-filter: blur(15px); border: 1px solid rgba(255, 255, 255, 0.1); border-radius: 12px; box-shadow: 0 15px 40px rgba(0, 0, 0, 0.5); z-index: 1000; min-width: 250px; padding: 10px 0; animation: fadeInDown 0.2s ease forwards; text-align: left; }
    @keyframes fadeInDown { from { opacity: 0; transform: translateY(-10px); } to { opacity: 1; transform: translateY(0); } }
    .dropdown-header { padding: 10px 20px; border-bottom: 1px solid rgba(255, 255, 255, 0.1); font-weight: 600; color: var(--text-primary); font-size: 15px; }
    .dropdown-item { padding: 12px 20px; display: flex; align-items: center; gap: 12px; color: var(--text-secondary); text-decoration: none; transition: all 0.2s; cursor: pointer; font-size: 14px; }
    .dropdown-item:hover { background: rgba(255, 255, 255, 0.05); color: var(--text-primary); }
    .dropdown-item i { width: 20px; text-align: center; }
    </style>`;

    const notifHTML = `<div id="notifDropdown" class="dropdown-menu">
        <div class="dropdown-header">Bildirimler (3 Yeni)</div>
        <a class="dropdown-item"><i class="fa-solid fa-car" style="color:var(--success);"></i><div>34 TEST 123 Çıkış Yaptı<br><small>2 dk önce</small></div></a>
        <a class="dropdown-item"><i class="fa-solid fa-triangle-exclamation" style="color:var(--warning);"></i><div>A-Blok Kapasite Doldu<br><small>15 dk önce</small></div></a>
        <a class="dropdown-item"><i class="fa-solid fa-wrench" style="color:var(--accent-primary);"></i><div>Sistem Güncellemesi<br><small>1 saat önce</small></div></a>
    </div>`;

    const profileHTML = `<div id="profileDropdown" class="dropdown-menu">
        <div class="dropdown-header">Sistem Yöneticisi<br><small style="color:var(--text-secondary);font-weight:400;font-size:12px;">admin@otopark.com</small></div>
        <a class="dropdown-item"><i class="fa-solid fa-user-gear"></i> Hesabım</a>
        <a class="dropdown-item"><i class="fa-solid fa-shield-halved"></i> Güvenlik Ayarları</a>
        <a class="dropdown-item" href="login.html" style="color:var(--danger); border-top: 1px dashed rgba(255,255,255,0.1); margin-top: 5px; padding-top: 15px;"><i class="fa-solid fa-arrow-right-from-bracket"></i> Sistemden Çıkış Yap</a>
    </div>`;

    document.head.insertAdjacentHTML('beforeend', styles);
    document.body.insertAdjacentHTML('beforeend', notifHTML + profileHTML);

    const nBtn = document.querySelector('.notification-btn');
    const nDrop = document.getElementById('notifDropdown');
    const pBtn = document.querySelector('.admin-profile');
    const pDrop = document.getElementById('profileDropdown');

    nBtn.addEventListener('click', (e) => {
        e.stopPropagation();
        pDrop.style.display = 'none';
        nDrop.style.display = nDrop.style.display === 'block' ? 'none' : 'block';
        const d = nBtn.querySelector('.dot'); if (d) d.style.display = 'none'; // Bildirimi "okundu" yap
    });

    pBtn.addEventListener('click', (e) => {
        e.stopPropagation();
        nDrop.style.display = 'none';
        pDrop.style.display = pDrop.style.display === 'block' ? 'none' : 'block';
    });

    document.addEventListener('click', () => {
        nDrop.style.display = 'none';
        pDrop.style.display = 'none';
    });
}

async function fetchDashboardData() {
    try {
        // 1. İstatistikleri Getir
        const statsRes = await fetch('http://localhost:5000/api/stats');
        if (statsRes.ok) {
            const stats = await statsRes.json();
            const statNumbers = document.querySelectorAll('.stat-number');
            if (statNumbers.length >= 3) {
                // Rakam animasyonları falan eklenebilir, şimdilik direkt yazıyoruz
                statNumbers[0].innerHTML = `${stats.carsInside}`;
                statNumbers[1].innerHTML = `${stats.emptySpots} <span>/ ${stats.totalCapacity}</span>`;
                statNumbers[2].innerHTML = `₺${stats.todayIncome.toLocaleString('tr-TR')}`;

                // Kapasite Progress bar
                const progressBar = document.querySelector('.progress-bar-fill');
                if (progressBar && stats.totalCapacity > 0) {
                    const pct = (stats.carsInside / stats.totalCapacity) * 100;
                    progressBar.style.width = `${pct}%`;
                    progressBar.style.backgroundColor = pct > 90 ? 'var(--danger)' : (pct > 75 ? 'var(--warning)' : 'var(--success)');
                }
            }
        }

        // 2. Son Araçları Getir
        const recentRes = await fetch('http://localhost:5000/api/recent');
        if (recentRes.ok) {
            const history = await recentRes.json();
            const tbody = document.querySelector('.data-table tbody');
            if (tbody) {
                tbody.innerHTML = '';
                history.forEach(item => {
                    const isActive = item.durum === 'İçeride';
                    const tr = document.createElement('tr');
                    tr.innerHTML = `
                        <td><span class="plate">${item.plaka}</span></td>
                        <td>
                            <div class="user-cell">
                                <span class="user-name">Müşteri</span>
                                <span class="car-type">${item.tip}</span>
                            </div>
                        </td>
                        <td>${item.giris}</td>
                        <td><span class="spot-badge">${item.alan}</span></td>
                        <td><span class="status-badge ${isActive ? 'active' : ''}" ${!isActive ? 'style="background:rgba(255,255,255,0.05);color:var(--text-secondary);border:1px solid rgba(255,255,255,0.1);"' : ''}>${item.durum}</span></td>
                        <td><button class="btn-action"><i class="fa-solid fa-ellipsis-vertical"></i></button></td>
                    `;
                    tbody.appendChild(tr);
                });
            }
        }
    } catch (err) {
        console.error("API Bağlantı Hatası: Veritabanı veya Backend çalışmıyor olabilir.", err);
    }
}
