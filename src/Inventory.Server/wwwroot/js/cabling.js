// Verkabelungskarte: Switches, Router und Firewalls mit ihren LLDP-Verbindungen, an den Ports Endgeräte, Rechner und Hosts mit
// ihren VMs. Ein Baum von den Gateways nach unten; die Daten baut der Server (CablingMapBuilder), gezeichnet wird mit Cytoscape.js
// (wwwroot/lib/cytoscape, MIT) wie die Netzwerkkarte der Subnetze. Hell für die Karte, dunkel für den Leitstand.
window.inventoryCabling = (() => {
    const css = (name, fallback) => getComputedStyle(document.documentElement).getPropertyValue(name).trim() || fallback;
    const infrastructure = new Set(['Switch', 'Router', 'Firewall']);
    const isInfra = n => (n.type === 'device' || n.type === 'neighbor') && infrastructure.has(n.icon);
    const isEnd = n => !isInfra(n);

    // Cytoscape lädt netmap.js beim ersten Bedarf; hier dasselbe, falls die Verkabelung zuerst geöffnet wird.
    let loading = null;
    function load(source) {
        if (window.cytoscape) return Promise.resolve();
        loading ??= new Promise((resolve, reject) => {
            const script = document.createElement('script');
            script.src = source;
            script.onload = resolve;
            script.onerror = reject;
            document.head.appendChild(script);
        });
        return loading;
    }

    /** Eine Karte in einem Element; Verkabelung und Leitstand haben je eine eigene. */
    function view(element, map, options, dotnet) {
        const labels = options.labels, paths = options.paths, dark = !!options.dark;
        let cy = null, vlan = null, ends = true, ports = true, query = '', hot = null;

        function palette() {
            if (dark)
                return { text: '#e6edf7', muted: '#a9b6cc', surface: '#111a2e', card: '#16223a', primary: '#60a5fa', gateway: '#1d3461', lines: '#4a5b7c',
                    mac: '#7b8aa6', host: '#a78bfa', hostCard: '#1c1736', ghost: '#fcd34d', ghostCard: '#2a2110', group: '#121b2d', hot: '#fbbf24', select: '#fbbf24' };
            const primary = css('--mud-palette-primary', '#0664aa');
            return { text: css('--mud-palette-text-primary', '#212121'), muted: css('--mud-palette-text-secondary', '#5f6368'), surface: css('--mud-palette-surface', '#ffffff'),
                card: css('--mud-palette-surface', '#ffffff'), primary, gateway: css('--mud-palette-primary-darken', primary), lines: primary,
                mac: css('--mud-palette-text-secondary', '#6b7280'), host: '#6d28d9', hostCard: css('--mud-palette-surface', '#ffffff'), ghost: '#b45309',
                ghostCard: css('--mud-palette-surface', '#ffffff'), group: css('--mud-palette-background-gray', '#eef2f7'), hot: '#c2410c', select: '#c2410c' };
        }

        /**
         * Ein MudBlazor-Symbol als SVG in einer Farbe; der unsichtbare Rahmenpfad (fill="none") bleibt leer. Breite und Höhe müssen
         * drinstehen: Ohne sie zeichnet Cytoscape das Bild je nach Zoomstufe zu klein in die linke obere Ecke.
         */
        function icon(kind, color) {
            const path = paths[kind] || paths.Unknown || '';
            return 'data:image/svg+xml;utf8,' + encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="${color}">${path}</svg>`);
        }

        /** Lange Portlisten kurz: bis zu drei Ports einzeln, sonst ihre Anzahl. */
        function portText(text) {
            if (!text) return '';
            const list = text.split(', ');
            return list.length <= 3 ? text : labels.ports.replace('{0}', list.length);
        }

        const vms = count => count === 1 ? labels.vm : labels.vms.replace('{0}', count);

        // Cytoscape bricht nur an Leerzeichen um: Ein Name wie "Expert-HO-M5800-RZ-Alt" lief sonst über das Symbol und
        // über den Rand des Knotens hinaus (beim dunklen Gateway weiß auf weiß, also abgeschnitten). Deshalb bricht der Name
        // hier selbst um: nach - _ . / und Leerzeichen, ein Stück, das allein zu breit ist, dort, wo die Zeile voll ist.
        // Höchstens zwei Zeilen, der Rest endet mit "…"; zweizeilige Knoten werden höher (Klasse "tall").
        const FONT = dark ? 'Inter, "Segoe UI", Roboto, Arial, sans-serif' : 'Roboto, Helvetica, Arial, sans-serif';
        const measure = (() => {
            const context = document.createElement('canvas').getContext('2d');
            return (text, size) => { context.font = `${size}px ${FONT}`; return context.measureText(text).width; };
        })();
        // Etwas schmaler als text-max-width, damit Cytoscape die Zeilen nicht noch einmal umbricht.
        const NAME = { infra: { size: 14, max: 106 }, end: { size: 13, max: 90 } };
        const fitted = new Map();

        function fitName(name, n) {
            const key = `${isInfra(n)}|${name}`;
            if (fitted.has(key)) return fitted.get(key);
            const { size, max } = NAME[isInfra(n) ? 'infra' : 'end'];
            const pieces = (name ?? '').split(/(?<=[-_./\s])/).flatMap(piece => {
                const parts = [];
                while (piece.length > 1 && measure(piece, size) > max) {
                    let cut = piece.length - 1;
                    while (cut > 1 && measure(piece.slice(0, cut), size) > max) cut--;
                    parts.push(piece.slice(0, cut));
                    piece = piece.slice(cut);
                }
                return [...parts, piece];
            });
            const lines = [''];
            for (const piece of pieces) {
                const line = lines[lines.length - 1];
                if (line && measure((line + piece).trimEnd(), size) > max) lines.push(piece);
                else lines[lines.length - 1] = line + piece;
            }
            if (lines.length > 2) {
                let second = lines[1].trimEnd();
                while (second.length > 1 && measure(second + '…', size) > max) second = second.slice(0, -1);
                lines.splice(1, lines.length, second.replace(/[-_./\s]+$/, '') + '…');
            }
            const result = { text: lines.map(l => l.trimEnd()).join('\n'), tall: lines.length > 1 };
            fitted.set(key, result);
            return result;
        }

        function nodeLabel(n) {
            const kind = labels.kinds[n.icon] || n.icon;
            const name = () => fitName(n.label, n).text;
            switch (n.type) {
                case 'computers': return n.count === 1 ? labels.computer : labels.computers.replace('{0}', n.count);
                case 'devices': return `${kind}\n${labels.devices.replace('{0}', n.count)}`;
                case 'vms': return `${vms(n.count)}\n${labels.hostUnknown}`;
                case 'host': return `${name()}\n${vms(n.count)}`;
                case 'neighbor': return `${name()}\n${labels.notInInventory}`;
                default: return `${name()}\n${kind}`;
            }
        }

        function edgeLabel(e) {
            if (e.kind === 'guess') return labels.guess;
            if (e.kind === 'lldp') return e.targetPort ? `${portText(e.sourcePort)} ↔ ${portText(e.targetPort)}` : portText(e.sourcePort);
            return portText(e.sourcePort);
        }

        function elements() {
            const p = palette();
            const nodes = map.nodes.map(n => {
                const classes = [n.type, isInfra(n) ? 'infra' : 'end'];
                if (n.type === 'device' && (n.icon === 'Firewall' || n.icon === 'Router')) classes.push('gateway');
                if (!n.online) classes.push('offline');
                if (['host', 'neighbor', 'device'].includes(n.type) && fitName(n.label, n).tall) classes.push('tall');
                const color = n.type === 'device' && classes.includes('gateway') ? '#ffffff'
                    : n.type === 'host' || n.type === 'vms' ? p.host : n.type === 'neighbor' ? p.ghost : isInfra(n) ? p.primary : p.muted;
                return { group: 'nodes', classes: classes.join(' '), data: { id: n.id, label: nodeLabel(n), icon: icon(n.type === 'host' ? 'Hypervisor' : n.icon, color), raw: n } };
            });
            const edges = map.edges.map((e, i) => ({ group: 'edges', classes: e.kind, data: { id: `e${i}`, source: e.source, target: e.target, label: edgeLabel(e), raw: e } }));
            return [...nodes, ...edges];
        }

        function style() {
            const p = palette();
            const font = FONT;
            return [
                { selector: 'node', style: {
                    'shape': 'round-rectangle', 'width': 160, 'height': 54, 'background-color': p.card, 'border-width': 1.5, 'border-color': p.primary,
                    'label': 'data(label)', 'color': p.text, 'font-size': 14, 'font-family': font, 'text-wrap': 'wrap', 'text-max-width': 112,
                    'text-valign': 'center', 'text-halign': 'center', 'text-margin-x': 16, 'text-justification': 'left', 'line-height': 1.3,
                    'background-image': 'data(icon)', 'background-width': 26, 'background-height': 26, 'background-position-x': 10, 'background-position-y': '50%',
                    'background-clip': 'none', 'background-fit': 'none', 'transition-property': 'opacity', 'transition-duration': 150 } },
                { selector: 'node.gateway', style: { 'background-color': p.gateway, 'border-color': p.gateway, 'color': '#ffffff' } },
                { selector: 'node.end', style: { 'width': 140, 'height': 48, 'background-width': 22, 'background-height': 22, 'border-width': 1, 'border-color': dark ? '#33415c' : css('--mud-palette-lines-inputs', '#b9c2ce'), 'text-max-width': 96, 'font-size': 13 } },
                { selector: 'node.computers, node.devices', style: { 'background-color': p.group } },
                { selector: 'node.host', style: { 'width': 150, 'height': 50, 'border-width': 1.5, 'border-color': p.host, 'background-color': p.hostCard } },
                { selector: 'node.tall', style: { 'height': 72 } },
                { selector: 'node.end.tall', style: { 'height': 64 } },
                { selector: 'node.vms', style: { 'border-width': 1.5, 'border-style': 'dashed', 'border-color': p.host, 'background-color': p.hostCard } },
                { selector: 'node.neighbor', style: { 'border-width': 1.5, 'border-style': 'dashed', 'border-color': p.ghost, 'background-color': p.ghostCard } },
                { selector: 'node.offline', style: { 'opacity': 0.6 } },
                { selector: 'edge', style: {
                    'width': 1.75, 'line-color': p.mac, 'line-style': 'dashed', 'line-dash-pattern': [5, 4], 'curve-style': 'taxi',
                    'taxi-direction': 'vertical', 'taxi-turn': 22, 'taxi-turn-min-distance': 4, 'opacity': 0.9,
                    'target-label': 'data(label)', 'target-text-offset': 24, 'font-size': 12, 'font-family': font, 'color': p.text,
                    'text-background-color': p.surface, 'text-background-opacity': 1, 'text-background-padding': 2, 'text-background-shape': 'roundrectangle',
                    'text-border-color': dark ? '#33415c' : css('--mud-palette-lines-inputs', '#b9c2ce'), 'text-border-width': 1, 'text-border-opacity': 1,
                    'transition-property': 'opacity', 'transition-duration': 150 } },
                { selector: 'edge.lldp', style: { 'width': 2.5, 'line-color': p.lines, 'line-style': 'solid' } },
                { selector: 'edge.guess', style: { 'width': 2, 'line-color': p.host, 'line-style': 'dotted', 'color': p.host } },
                { selector: 'edge.nolabel', style: { 'target-label': '' } },
                { selector: '.hidden', style: { 'display': 'none' } },
                { selector: '.dim', style: { 'opacity': 0.25 } },
                { selector: 'node.hot', style: { 'underlay-color': p.hot, 'underlay-opacity': 0.9, 'underlay-padding': 4, 'underlay-shape': 'round-rectangle' } },
                { selector: 'node.sel', style: { 'border-width': 3, 'border-color': p.select } },
            ];
        }

        /** Je zusammenhängendem Teil eine Wurzel: ein Gateway, sonst der Switch mit den meisten Verbindungen. */
        function roots() {
            return cy.elements(':visible').components().map(part => {
                const nodes = part.nodes();
                const rank = n => (n.hasClass('gateway') ? 1000 : 0) + (n.hasClass('infra') ? 100 : 0) + n.degree();
                return nodes.max(rank).ele;
            });
        }

        // Baum von den Wurzeln nach unten. Unter jedem Knoten stehen nebeneinander erst die Teilbäume seiner Kinder mit eigenen
        // Kindern (Switches), daneben seine Endgeräte: bis vier in einer Reihe, sonst in zwei versetzten Reihen, damit die Linie
        // zur zweiten Reihe durch die Lücke der ersten läuft. So bleibt die Karte schmal, auch wenn viele Switches viele Geräte haben.
        const SLOT = 160, ROW = 116;

        function positions() {
            const visible = cy.nodes().not('.hidden');
            const kids = new Map(), seen = new Set();
            // Nach dem Namen, nicht nach der umbrochenen Beschriftung.
            const sortName = node => node.data('raw').label ?? node.data('label');
            const order = (a, b) => (b.hasClass('infra') - a.hasClass('infra')) || (b.degree() - a.degree()) || sortName(a).localeCompare(sortName(b));
            for (const root of roots()) {
                if (seen.has(root.id())) continue;
                seen.add(root.id());
                const queue = [root];
                while (queue.length) {
                    const node = queue.shift();
                    const next = node.neighborhood('node').filter(n => !n.hasClass('hidden') && !seen.has(n.id())).sort(order);
                    next.forEach(n => seen.add(n.id()));
                    kids.set(node.id(), next.toArray());
                    queue.push(...next.toArray());
                }
            }
            const size = new Map();
            function measure(node) {
                const children = kids.get(node.id()) || [];
                const branches = children.filter(c => (kids.get(c.id()) || []).length > 0);
                const leaves = children.filter(c => !(kids.get(c.id()) || []).length);
                const cols = leaves.length <= 4 ? leaves.length : Math.ceil(leaves.length / 2);
                const leafWidth = leaves.length ? cols * SLOT + (leaves.length > 4 ? SLOT / 2 : 0) : 0;
                const branchWidth = branches.reduce((sum, b) => sum + measure(b), 0);
                const width = Math.max(SLOT, leafWidth + branchWidth);
                size.set(node.id(), { width, branches, leaves, cols, leafWidth, branchWidth });
                return width;
            }
            const result = {};
            function place(node, left, y) {
                const s = size.get(node.id());
                result[node.id()] = { x: left + s.width / 2, y };
                let x = left + (s.width - s.leafWidth - s.branchWidth) / 2;
                for (const branch of s.branches) {
                    place(branch, x, y + ROW);
                    x += size.get(branch.id()).width;
                }
                s.leaves.forEach((leaf, i) => {
                    const row = i < s.cols ? 0 : 1, col = row ? i - s.cols : i;
                    result[leaf.id()] = { x: x + col * SLOT + SLOT / 2 + row * SLOT / 2, y: y + ROW * (row + 1) };
                });
            }
            let left = 0;
            for (const root of roots()) {
                if (result[root.id()]) continue;
                measure(root);
                place(root, left, 0);
                left += size.get(root.id()).width + SLOT / 2;
            }
            // Was der Baum nicht erreicht hat (sollte nicht vorkommen), steht rechts daneben.
            visible.filter(n => !result[n.id()]).forEach(n => { result[n.id()] = { x: left + SLOT / 2, y: 0 }; left += SLOT; });
            return result;
        }

        function arrange(animate) {
            const at = positions();
            cy.elements().not('.hidden').layout({ name: 'preset', positions: n => at[n.id()], fit: true, padding: 30, animate, animationDuration: 300 }).run();
        }

        /** Endgeräte, Portbeschriftung, VLAN, Suche und Hervorhebung anwenden; geändert wird nur, was sich zeigt. */
        function apply(relayout) {
            cy.batch(() => {
                cy.nodes().forEach(node => node.toggleClass('hidden', !ends && isEnd(node.data('raw'))));
                cy.edges().forEach(edge => edge.toggleClass('hidden', edge.source().hasClass('hidden') || edge.target().hasClass('hidden')));
                cy.edges().forEach(edge => edge.toggleClass('nolabel', !ports && edge.data('raw').kind !== 'guess'));
                const q = query.trim().toLowerCase();
                cy.nodes().forEach(node => {
                    const n = node.data('raw');
                    const inVlan = vlan === null || (n.vlans?.length ? n.vlans.includes(vlan) : isInfra(n));
                    const found = !q || `${n.label} ${n.address || ''} ${n.search || ''}`.toLowerCase().includes(q);
                    const isHot = hot === null || hot.includes(n.id);
                    node.toggleClass('dim', !(inVlan && found && isHot));
                    node.toggleClass('hot', hot !== null && hot.includes(n.id));
                });
                cy.edges().forEach(edge => edge.toggleClass('dim', edge.source().hasClass('dim') || edge.target().hasClass('dim')));
            });
            if (relayout) arrange(true);
        }

        cy = cytoscape({ container: element, elements: elements(), style: style(), wheelSensitivity: 0.3, minZoom: 0.1, maxZoom: 2.5,
            boxSelectionEnabled: false, autounselectify: true });
        arrange(false);
        cy.on('tap', 'node', e => {
            cy.nodes().removeClass('sel');
            e.target.addClass('sel');
            dotnet?.invokeMethodAsync('Select', e.target.id());
        });
        cy.on('tap', e => {
            if (e.target !== cy) return;
            cy.nodes().removeClass('sel');
            dotnet?.invokeMethodAsync('Select', null);
        });
        cy.on('mouseover', 'node', () => { element.style.cursor = 'pointer'; });
        cy.on('mouseout', 'node', () => { element.style.cursor = ''; });

        return {
            select(id) {
                if (!cy) return;
                cy.nodes().removeClass('sel');
                const node = id ? cy.getElementById(id) : null;
                if (node?.nonempty()) {
                    node.addClass('sel');
                    cy.animate({ center: { eles: node } }, { duration: 300 });
                }
            },
            setVlan(value) { vlan = value ?? null; if (cy) apply(false); },
            setEnds(value) { ends = value; if (cy) apply(true); },
            setPorts(value) { ports = value; if (cy) apply(false); },
            search(text) {
                query = text || '';
                if (!cy) return;
                apply(false);
                const q = query.trim();
                const found = cy.nodes(':visible').not('.dim');
                if (q && found.nonempty()) cy.animate({ fit: { eles: found, padding: 80 } }, { duration: 300 });
            },
            /** Hebt die Knoten eines Befunds hervor; null = alle wieder normal. */
            highlight(ids) {
                hot = ids && ids.length ? ids : null;
                if (!cy) return;
                if (hot && !ends && hot.some(id => isEnd(cy.getElementById(id).data('raw') || {}))) { ends = true; apply(true); } else apply(false);
                if (hot) {
                    const nodes = cy.collection(hot.map(id => cy.getElementById(id)).filter(n => n.nonempty()));
                    if (nodes.nonempty()) cy.animate({ fit: { eles: nodes.closedNeighborhood(), padding: 90 } }, { duration: 300 });
                } else cy.animate({ fit: { eles: cy.elements(':visible'), padding: 30 } }, { duration: 300 });
            },
            /** Für Tests und Fehlersuche im Browser. */
            instance() { return cy; },
            fit() { cy?.animate({ fit: { eles: cy.elements(':visible'), padding: 30 } }, { duration: 300 }); },
            png() {
                if (!cy) return;
                const link = document.createElement('a');
                link.href = cy.png({ full: true, scale: 2, bg: palette().surface });
                link.download = dark ? 'network-overview.png' : 'network-cabling.png';
                link.click();
            },
            dispose() {
                cy?.destroy();
                cy = null;
            },
        };
    }

    return {
        async create(element, data, options, reference, library) {
            await load(library);
            // Am Element hängt die Karte für Tests und Fehlersuche im Browser (element.cabling.instance()).
            element.cabling = view(element, data, options, reference);
            return element.cabling;
        },
    };
})();
