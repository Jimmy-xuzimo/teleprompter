'use strict';

const byId = id => document.getElementById(id);
const frame = byId('frame');
const surface = byId('surface');
const text = byId('text');
const range = document.createRange();
const bridge = window.chrome?.webview;
const send = message => bridge?.postMessage(message);
const clamp = (value, lo, hi) => Math.min(hi, Math.max(lo, value));
const pixels = value => value + 'px';

let layout, blocks = [], starts = [], total = 0, line = 1, max = 0;
let scale = 1, flipY = false, layoutRequest = 0, raf = 0, offset = 0;
let playback = { position: 0, speed: 0, running: false, black: false, countdown: 0, time: 0, origin: 0 };
let currentText;

function fit() {
    if (!layout) return;
    scale = Math.min(innerWidth / layout.width, innerHeight / layout.height);
    if (!scale) scale = 1;
    frame.style.transform = 'translate(-50%, -50%) scale(' + scale + ')';
}

function lastAtOrBefore(items, value) {
    let low = 0, high = items.length;
    while (low < high) {
        const middle = (low + high) >>> 1;
        if (items[middle] <= value + 0.02) low = middle + 1;
        else high = middle;
    }
    return Math.max(0, low - 1);
}

function glyphOffset(node, index) {
    if (!node || !node.length) return 0;
    const i = clamp(index, 0, node.length - 1);
    return node.data.charCodeAt(i) >= 0xDC00 && node.data.charCodeAt(i) <= 0xDFFF && i ? i - 1 : i;
}

function glyphTop(block, index) {
    const node = block.firstChild;
    if (!node || !node.length) return block.offsetTop;
    const i = glyphOffset(node, index);
    const width = node.data.codePointAt(i) > 0xFFFF ? 2 : 1;
    range.setStart(node, i);
    range.setEnd(node, i + width);
    const rect = range.getBoundingClientRect();
    const parent = block.getBoundingClientRect();
    const deviation = flipY ? parent.bottom - rect.bottom : rect.top - parent.top;
    const lineTop = Math.max(0, Math.round((deviation - (line - rect.height / scale) / 2 * scale) / scale / line) * line);
    return block.offsetTop + lineTop;
}

function positionFor(anchor) {
    const point = clamp(anchor?.offset ?? 0, 0, total);
    const index = lastAtOrBefore(starts, point);
    const block = text.children[index];
    return block ? clamp(glyphTop(block, point - starts[index]) + (anchor?.fraction ?? 0) * line, 0, max) : 0;
}

function anchorAt(value) {
    const pos = clamp(value, 0, max);
    const tops = blocks;
    const index = lastAtOrBefore(tops, pos);
    const block = text.children[index];
    const length = block.firstChild?.length ?? 0;
    let low = 0, high = length;
    while (low < high) {
        const middle = (low + high) >>> 1;
        if (glyphTop(block, middle) + line <= pos + 0.5) low = middle + 1;
        else high = middle;
    }
    const indexInLine = glyphOffset(block.firstChild, low);
    // During a paragraph gap the previous line remains the reading anchor.
    return { offset: starts[index] + indexInLine, fraction: clamp((pos - glyphTop(block, indexInLine)) / line, 0, .99) };
}

function adjacentLine(position, direction) {
    const index = lastAtOrBefore(blocks, position);
    const block = text.children[index];
    const start = blocks[index];
    const last = glyphTop(block, (block.firstChild?.length ?? 1) - 1);
    const lineStart = start + Math.floor(Math.max(0, position - start + .5) / line) * line;
    if (direction > 0) return lineStart + line <= last + 1 ? lineStart + line : blocks[index + 1] ?? max;
    if (position > last + line) return last;
    if (lineStart > start + 1) return lineStart - line;
    const previous = text.children[index - 1];
    return previous ? glyphTop(previous, (previous.firstChild?.length ?? 1) - 1) : 0;
}

function rebuild(copy) {
    const source = copy || '';
    const lines = source.split('\n');
    const frag = document.createDocumentFragment();
    let start = 0;
    starts = lines.map(value => {
        const block = document.createElement('p');
        block.textContent = value;
        frag.append(block);
        const result = start;
        start += value.length + 1;
        return result;
    });
    text.replaceChildren(frag);
    total = source.length;
}

function applyLayout(message) {
    layout = message;
    const a = message.style;
    frame.style.width = pixels(message.width);
    frame.style.height = pixels(message.height);
    fit();
    const mirrorX = a.mirrorX && !message.straight;
    flipY = a.mirrorY && !message.straight;
    surface.style.transform = 'scale(' + (mirrorX ? -1 : 1) + ',' + (flipY ? -1 : 1) + ')';
    byId('countdown').style.transform = surface.style.transform;
    byId('countdown').style.fontSize = pixels(Math.min(message.height * .19, message.width * .30));
    surface.style.background = a.background;
    const top = message.height * a.top / 100;
    const bottom = message.height * a.bottom / 100;
    const usable = message.height - top - bottom;
    const left = message.width * a.left / 100;
    const right = message.width * a.right / 100;
    const width = (message.width - left - right) * a.width / 100;
    const side = (message.width - left - right - width) / 2;
    const clip = byId('clip');
    Object.assign(clip.style, { top: pixels(top), bottom: pixels(bottom), left: pixels(left + side), right: pixels(right + side) });
    line = a.size * a.line;
    const guide = usable * a.guidePosition / 100;
    const focus = Math.min(usable * a.focusHeight / 200, guide, usable - guide);
    const reference = top + guide;
    Object.assign(text.style, {
        top: pixels(guide - line / 2), color: a.foreground,
        fontFamily: '"' + a.font.replace(/["\\]/g, '') + '", "Microsoft YaHei", "Segoe UI", sans-serif',
        fontSize: pixels(a.size), fontWeight: a.weight, lineHeight: pixels(line),
        letterSpacing: pixels(a.letter), textAlign: a.align
    });
    if (currentText !== message.text) {
        currentText = message.text;
        rebuild(message.text);
    }
    for (let i = 0; i < text.children.length; i++) {
        text.children[i].style.marginBottom = i === text.children.length - 1 ? '0' : pixels(a.paragraph);
    }
    const marker = byId('guide');
    marker.hidden = !a.guide;
    Object.assign(marker.style, { top: pixels(reference), left: pixels(left + side / 2), right: pixels(right + side / 2), opacity: a.guideOpacity / 100 });
    marker.style.setProperty('--guide-color', a.guideColor);
    const highlight = byId('highlight');
    highlight.hidden = !a.highlight;
    Object.assign(highlight.style, {
        top: pixels(reference - focus), height: pixels(focus * 2), background: a.guideColor, opacity: a.highlightOpacity / 100
    });
    const dimTop = byId('dim-top'), dimBottom = byId('dim-bottom');
    dimTop.hidden = dimBottom.hidden = !a.dim;
    Object.assign(dimTop.style, { top: '0', height: pixels(reference - focus), background: a.background, opacity: a.dimOpacity / 100 });
    Object.assign(dimBottom.style, { top: pixels(reference + focus), bottom: '0', background: a.background, opacity: a.dimOpacity / 100 });

    // Snapshot the paragraph coordinates once. Frames only update a compositor transform.
    blocks = Array.from(text.children, el => el.offsetTop);
    const tail = text.lastElementChild;
    max = message.text.trim() && tail ? Math.max(0, tail.offsetTop + tail.offsetHeight - line) : 0;
    const target = positionFor(message.anchor);
    playback = { position: target, speed: 0, running: false, black: message.black, countdown: 0, time: 0, origin: 0 };
    paint();
    send({ type: 'layout', revision: message.revision, max, line, page: Math.max(line, usable - line), target });
}

function paint() {
    raf = 0;
    offset = clamp(playback.position + (playback.running ? (performance.now() - playback.origin) * playback.speed / 1000 : 0), 0, max);
    text.style.transform = 'translate3d(0,' + pixels(-offset) + ',0)';
    byId('black').hidden = !playback.black;
    const countdown = byId('countdown');
    countdown.hidden = !playback.countdown;
    if (!countdown.hidden && countdown.textContent !== String(playback.countdown)) countdown.textContent = playback.countdown;
    if (playback.running && offset < max) raf = requestAnimationFrame(paint);
}

function receive(event) {
    const message = event.data;
    if (message.type === 'layout') {
        if (raf) cancelAnimationFrame(raf);
        const request = ++layoutRequest;
        queueMicrotask(() => { if (request === layoutRequest) applyLayout(message); });
        return;
    }
    if (message.type === 'playback' && message.revision === layout?.revision) {
        if (raf) cancelAnimationFrame(raf);
        const transit = clamp(Date.now() - message.time, 0, 100);
        playback = { ...message, origin: performance.now() - transit };
        paint();
    }
    if (message.type === 'black') byId('black').hidden = !message.value;
    if (message.revision !== layout?.revision) return;
    if (message.type === 'anchor' && blocks.length) {
        send({ type: 'anchor', revision: layout.revision, token: message.token, anchor: anchorAt(message.position) });
    }
    if (message.type === 'locate') {
        send({ type: 'locate', revision: layout.revision, position: positionFor(message.anchor) });
    }
    if (message.type === 'step' && blocks.length) {
        send({ type: 'locate', revision: layout.revision, position: clamp(adjacentLine(message.position, message.direction), 0, max) });
    }
}

window.addEventListener('resize', fit);
bridge?.addEventListener('message', receive);
send({ type: 'ready' });
