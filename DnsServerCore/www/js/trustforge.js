// TrustForge presentation layer. The native tabs, permission checks and chart datasets remain authoritative.
const TrustForgeUI = (() => {
    "use strict";
    const el = id => document.getElementById(id);
    const paths = {
        Dashboard: "M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z",
        Zones: "M2 12a10 10 0 1 0 20 0 10 10 0 1 0-20 0M2 12h20M12 2q-9 10 0 20 9-10 0-20",
        CachedZones: "M3 6a9 3 0 1 0 18 0 9 3 0 1 0-18 0M3 6v12c0 4 18 4 18 0V6M3 12c0 4 18 4 18 0",
        AllowedZones: "M12 2 3 6v6q0 6 9 10 9-4 9-10V6zM8 12l3 3 5-6",
        BlockedZones: "M2 12a10 10 0 1 0 20 0 10 10 0 1 0-20 0M5 5l14 14",
        Apps: "M12 2 2 7l10 5 10-5zM2 12l10 5 10-5M2 17l10 5 10-5",
        DnsClient: "M3 12h4l3-8 4 16 3-8h4",
        Settings: "M4 7h5m5 0h6M4 17h10m5 0h1M9 4h5v6H9zM14 14h5v6h-5z",
        Dhcp: "M8 2h8v6H8zM3 16h7v6H3zM14 16h7v6h-7zM12 8v4M6 16v-4h12v4",
        Admin: "M12 2a4 4 0 1 0 0 8 4 4 0 0 0 0-8M4 21v-2a8 6 0 0 1 16 0v2",
        Logs: "M5 2h10l4 4v16H5zM9 8h3M9 12h6M9 16h6",
        About: "M2 12a10 10 0 1 0 20 0 10 10 0 1 0-20 0M12 11v5M12 7v.4",
        menu: "M3 6h18M3 12h18M3 18h18",
        moon: "M20.5 14a9 9 0 0 1-11-11 9.4 9.4 0 1 0 11 11Z",
        sun: "M7 12a5 5 0 1 0 10 0 5 5 0 1 0-10 0M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1 1m12 12 1 1M5 19l1-1M18 6l1-1",
        refresh: "M20 9a8.5 8.5 0 1 0 0 6M20 3v6h-6",
        users: "M9 3a4 4 0 1 0 0 8 4 4 0 1 0 0-8M2 21a7 6 0 0 1 14 0M16 4a4 4 0 0 1 0 7M18 15q4 1 4 6"
    };
    const icon = name => '<svg aria-hidden="true" viewBox="0 0 24 24" class="tf-icon"><path d="' + paths[name] + '"/></svg>';
    const palette = ['#059889','#5484ea','#e98e37','#9271d2','#d75b6b','#2fa6cc','#bb9766','#739359','#8c8094','#657e94','#c86aaa'];
    const lineColors = [0,5,4,3,6,7,8,1,2,9,10];
    const tr = TrustForgeLanguage.text;
    const node = (tag, cls, text) => {
        const item = document.createElement(tag);
        item.className = cls;
        if (text) item.textContent = text;
        return item;
    };
    let lastStats, updated;
    function closeNav() {
        document.body.classList.remove('tf-open');
        el('tf-menu').setAttribute('aria-expanded','false');
    }
    function heading() {
        if (!document.body.classList.contains('tf-signed')) {
            document.title = 'TrustForge DNS';
            return;
        }
        const active = el('tf-nav').querySelector('li.active a');
        if (!active) return;
        const name = active.textContent.trim();
        el('tf-heading').textContent = name;
        el('tf-breadcrumb').textContent = tr('DNS management') + '  /  ' + name;
        document.title = name + ' · TrustForge DNS';
    }
    function navigation() {
        const nav = el('mainPanelTabListDashboard').parentElement;
        nav.id = 'tf-nav';
        nav.setAttribute('aria-label','DNS');
        for (const li of nav.children) {
            const key = li.id.replace('mainPanelTabList','');
            li.querySelector('a').insertAdjacentHTML('afterbegin',icon(key));
        }
        const panel = el('pageMain').firstElementChild;
        const title = panel.querySelector('.panel-title');
        title.replaceChildren(node('span','','DNS'),el('lblDnsServerDomain'));
        title.id = 'tf-instance';
        nav.after(title);
        const header = panel.firstElementChild;
        header.classList.add('tf-page-head');
        const h = node('h1','');
        h.id = 'tf-heading';
        header.prepend(h);
        const menu = el('tf-menu');
        menu.innerHTML = icon('menu');
        menu.onclick = () => menu.setAttribute('aria-expanded', String(document.body.classList.toggle('tf-open')));
        document.addEventListener('keydown', e => { if (e.key === 'Escape') closeNav(); });
        document.addEventListener('click', e => { if (!menu.contains(e.target)) closeNav(); });
        new MutationObserver(heading).observe(nav,{subtree:true,attributes:true,attributeFilter:['class']});
        el('footer').innerHTML='<div>TrustForge DNS &nbsp; · &nbsp; Technitium DNS Server &nbsp; © 2026 Shreyas Zare &nbsp; · &nbsp; GPL v3.0</div>';
        el('pageLogin').querySelector('.panel-title').innerHTML='<img alt="" width="40" src="img/trustforge.svg">TrustForge DNS';
        el('tf-lang').onclick = () => { TrustForgeLanguage.toggle(); sync(); };
        el('tf-theme').onclick = () => changeTheme(document.body.classList.contains('dark-mode') ? 'light' : 'dark');
        new MutationObserver(sync).observe(document.body,{attributes:true,attributeFilter:['class']});
    }

    function layout() {
        const dash = el('divDashboard'), stats = dash.querySelector('.stats-panel');
        const range = el('mainPanelTabPaneDashboard').firstElementChild;
        range.classList.add('tf-range');
        range.insertAdjacentHTML('beforeend','<span id="tf-time"></span><button id="tf-refresh" type="button" class="tf-tool">'+icon('refresh')+'Refresh</button>');
        el('tf-refresh').onclick = () => refreshDashboard();
        const grid = node('div','tf-grid');
        const cards = node('div','tf-cards stats-panel');
        const first = ['total-queries','no-error','cache-hit','clients'];
        first.forEach((key,i) => {
            const item = stats.querySelector('.'+key);
            item.insertAdjacentHTML('afterbegin','<span class="tf-kpi-icon">'+icon(['DnsClient','AllowedZones','CachedZones','users'][i])+'</span>');
            item.querySelector('.title').textContent = ['Total queries','Success rate','Cache hit rate','Active clients'][i];
            item.append(node('span','tf-spark'));
            cards.append(item);
        });
        stats.classList.add('tf-breakdown');
        const zones = dash.querySelector('.zone-stats-panel');
        const tables = ['tableTopDomains','tableTopClients','tableTopBlockedDomains'].map(id => el(id).closest('.panel'));
        const charts = ['canvasDashboardMain','canvasDashboardPie2','canvasDashboardPie','canvasDashboardPie3'].map(el);
        const chartPanels = charts.map((canvas,i) => {
            const box = node('section','tf-chart tf-chart-'+i);
            const head = node('div','tf-chart-head');
            head.append(node('h2','',['Query trend','Query types','Response sources','Protocols'][i]));
            const wrap = node('div','tf-plot');
            const legend = node('div','tf-legend');
            legend.id = canvas.id+'Legend';
            wrap.append(canvas);
            if (!i) head.append(legend);
            box.append(head,wrap);
            if (i) box.append(legend);
            return box;
        });
        // Keep every original statistic and table, including its menus and data attributes.
        const detail = node('section','tf-details');
        detail.append(node('h2','','Response details'),stats);
        const zonePanel = node('section','tf-details');
        zonePanel.append(node('h2','','Zone inventory'),zones);
        grid.append(chartPanels[0],chartPanels[1],...tables.slice(0,2),detail,chartPanels[2],chartPanels[3],tables[2],zonePanel);
        dash.replaceChildren(cards,grid);
    }

    function stats(data) {
        lastStats = data;
        updated = new Date();
        const sets = data.mainChartData.datasets;
        const total = sets.find(s=>s.label==='Total');
        const keys = ['Total','No Error','Cached','Clients'];
        el('divDashboard').querySelectorAll('.tf-spark').forEach((spark,i) => {
            const ds = sets.find(s=>s.label===keys[i]);
            spark.replaceChildren();
            if (!ds || ds.data.length<2) return;
            const values = ds.data.map((v,j)=> i===1 || i===2 ? (total?.data[j] ? 100*v/total.data[j] : 0) : Number(v));
            const peak = Math.max(1,...values);
            const points = values.map((v,j)=> (j*100/(values.length-1)).toFixed(2)+','+(32-29*v/peak).toFixed(2)).join(' ');
            spark.innerHTML='<svg viewBox="0 0 100 36" preserveAspectRatio="none" aria-hidden="true"><polygon points="0,36 '+points+' 100,36" fill="currentColor" opacity=".09"/><polyline points="'+points+'" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/></svg>';
        });
        sets.forEach((s,i)=>{
            const color=palette[lineColors[i]] || palette[0];
            Object.assign(s,{borderColor:color,backgroundColor:color+'17',borderWidth:2.3,
                pointRadius:s.data.length===1?3:0,pointHoverRadius:4,pointHitRadius:10,fill:s.label==='Total',
                hidden:!['Total','Cached','Blocked'].includes(s.label)});
        });
        for (const chart of [data.queryTypeChartData,data.queryResponseChartData,data.protocolTypeChartData]) {
            chart.datasets[0].backgroundColor=chart.labels.map((_,i)=>palette[i%palette.length]);
        }
    }
    function chartStyle(chart) {
        if (!chart.canvas.id.startsWith('canvasDashboard')) return;
        const options = chart.options;
        options.maintainAspectRatio=false;
        options.animation.duration=0;
        options.legend.display=false;
        const style = getComputedStyle(document.body);
        const muted=style.getPropertyValue('--tf-muted').trim();
        options.tooltips.callbacks.label = (t,d) => {
            const line = chart.config.type==='line';
            const ds=d.datasets[t.datasetIndex];
            return tr(line?ds.label:d.labels[t.index])+' · '+Number(ds.data[t.index]).toLocaleString();
        };
        if (chart.config.type==='line') {
            const x=options.scales.xAxes[0],y=options.scales.yAxes[0];
            Object.assign(x.ticks,{fontColor:muted,maxTicksLimit:8,maxRotation:0});
            Object.assign(y.ticks,{fontColor:muted,maxTicksLimit:6,precision:0});
            x.gridLines.display=false;
            Object.assign(y.gridLines,{drawBorder:false,borderDash:[4,4],color:style.getPropertyValue('--tf-line').trim(),zeroLineColor:muted});
        } else {
            options.cutoutPercentage=72;
            chart.data.datasets[0].borderColor=style.getPropertyValue('--tf-panel').trim();
        }
    }
    function legend(chart) {
        const box=el(chart.canvas.id+'Legend');
        if (!box) return;
        const line=chart.config.type==='line', ds=chart.data.datasets;
        const labels=line?ds.map(s=>s.label):chart.data.labels;
        box.replaceChildren();
        const extra=node('details','tf-more');
        extra.append(node('summary','',tr('More')));
        const list=node('div','tf-series');
        extra.append(list);
        const sum=ds[0]?.data.reduce((a,v)=>a+Number(v),0)||0;
        labels.forEach((label,i)=>{
            const button=node('button','tf-key',tr(label));
            button.type='button';
            let visible=line?chart.isDatasetVisible(i):!chart.getDatasetMeta(0).data[i]?.hidden;
            button.setAttribute('aria-pressed',String(visible));
            button.style.setProperty('--dot',line?ds[i].borderColor:ds[0].backgroundColor[i]);
            if (!line) button.append(node('strong','',sum?(100*ds[0].data[i]/sum).toFixed(1)+'%':'—'));
            button.onclick=()=>{
                if (line) chart.getDatasetMeta(i).hidden=visible;
                else chart.getDatasetMeta(0).data[i].hidden=visible;
                chart.update(0);
                saveChartLegendSettings(chart);
                visible=!visible;
                button.setAttribute('aria-pressed',String(visible));
            };
            (line && !['Total','Cached','Blocked'].includes(label)?list:box).append(button);
        });
        if (line && list.childElementCount) box.append(extra);
        if (!line && !sum) box.prepend(node('span','tf-empty',tr('No Data')));
    }
    function dashboardReady() {
        if (!lastStats) return;
        el('tf-time').textContent=tr('Updated')+' '+updated.toLocaleTimeString([], {hour12:false});
        for (const chart of [window.chartDashboardMain,window.chartDashboardPie,window.chartDashboardPie2,window.chartDashboardPie3]) {
            if (chart) {chart.update(0);legend(chart);}
        }
    }
    function sync() {
        const dark=document.body.classList.contains('dark-mode');
        const theme=el('tf-theme');
        theme.innerHTML=icon(dark?'sun':'moon');
        theme.title=tr(dark?'Light theme':'Dark theme');
        theme.setAttribute('aria-label',theme.title);
        el('tf-lang').textContent=TrustForgeLanguage.chinese?'EN':'中文';
        el('tf-lang').title=TrustForgeLanguage.chinese?'English':'简体中文';
        el('tf-menu').setAttribute('aria-label',tr('Menu'));
        heading();
        dashboardReady();
    }
    Chart.plugins.register({beforeUpdate:chartStyle});
    $(() => {
        navigation();
        layout();
        TrustForgeLanguage.init();
        sync();
    });
    return {stats,dashboardReady};
})();
