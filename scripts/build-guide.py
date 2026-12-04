"""Render the Chinese Markdown guide as self-contained offline HTML (stdlib only)."""
from pathlib import Path
import base64
import html
import re

ROOT = Path(__file__).resolve().parents[1]
DOCS = ROOT / 'docs'


def inline(text):
    text = html.escape(text)
    text = re.sub(r'`([^`]+)`', r'<code>\1</code>', text)
    text = re.sub(r'\*\*([^*]+)\*\*', r'<strong>\1</strong>', text)
    return re.sub(r'\[([^\]]+)\]\((https://[^ )]+)\)', r'<a href="\2" target="_blank" rel="noopener noreferrer">\1</a>', text)


def main():
    blocks, paragraph, toc = [], [], []
    kind = None
    heading_index = 0

    def flush():
        if paragraph:
            blocks.append('<p>' + inline(' '.join(paragraph)) + '</p>')
            paragraph.clear()

    def close_list():
        nonlocal kind
        if kind:
            blocks.append('</' + kind + '>')
            kind = None

    for line in (DOCS / '使用说明.md').read_text(encoding='utf-8-sig').splitlines():
        if not line.strip():
            flush()
            close_list()
            continue
        heading = re.match(r'^(#{1,3})\s+(.+)$', line)
        picture = re.fullmatch(r'!\[([^\]]*)\]\((images/[^)]+)\)', line)
        item = re.match(r'^(?:([-])\s+|\d+\.\s+)(.+)$', line)
        if heading:
            flush()
            close_list()
            level, title = len(heading[1]), heading[2]
            heading_index += 1
            anchor = 'section-' + str(heading_index)
            if level == 2:
                toc.append('<a href="#' + anchor + '">' + html.escape(title) + '</a>')
            blocks.append(f'<h{level} id="{anchor}">{html.escape(title)}</h{level}>')
        elif picture:
            flush()
            close_list()
            path = (DOCS / picture[2]).resolve()
            if not path.is_relative_to(DOCS.resolve()):
                raise ValueError('Image outside the documentation folder')
            data = base64.b64encode(path.read_bytes()).decode('ascii')
            blocks.append('<figure><img src="data:image/png;base64,' + data + '" alt="' + html.escape(picture[1], quote=True) + '"><figcaption>' + html.escape(picture[1]) + '</figcaption></figure>')
        elif item:
            flush()
            next_kind = 'ul' if item[1] else 'ol'
            if kind != next_kind:
                close_list()
                kind = next_kind
                blocks.append('<' + kind + '>')
            blocks.append('<li>' + inline(item[2]) + '</li>')
        else:
            close_list()
            paragraph.append(line)
    flush()
    close_list()
    icon = base64.b64encode((ROOT / 'assets' / 'DavDisk.png').read_bytes()).decode('ascii')
    template = '''<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>DavDisk 中文使用说明 · 1.2.0</title>
<style>
:root{font-family:"Microsoft YaHei UI","PingFang SC",system-ui,sans-serif;color:#1b2330;background:#f4f6fb;line-height:1.85;scroll-behavior:smooth}body{margin:0}header{background:#fff;border-bottom:1px solid #e4e8f1;padding:30px max(24px,calc((100vw - 1080px)/2));display:flex;gap:18px;align-items:center}header img{width:52px;height:52px}header strong{font-size:22px}header small{display:block;color:#5f697a}main{max-width:1080px;margin:28px auto;display:grid;grid-template-columns:230px 1fr;gap:24px;padding:0 20px}nav{position:sticky;top:20px;align-self:start;background:#fff;border:1px solid #e4e8f1;padding:18px;border-radius:3px;font-size:13px}nav a{display:block;padding:5px 0}article{background:#fff;border:1px solid #e4e8f1;border-radius:3px;padding:28px 36px;min-width:0}h1{font-size:27px;margin:0 0 12px}h2{font-size:20px;margin:34px 0 12px;padding-top:10px;border-top:1px solid #edf0f6;scroll-margin-top:20px}p,li{font-size:14px}li{padding:3px 0}a{color:#4f5fd4;text-decoration:none}a:hover{text-decoration:underline}code{background:#f0f3fa;border-radius:3px;padding:2px 5px;overflow-wrap:anywhere}figure{margin:24px 0;padding:18px;background:#f7f8fc;border-radius:3px;text-align:center}figure img{max-width:100%;max-height:650px;width:auto;height:auto;border:1px solid #e3e6f0}figcaption{font-size:12px;color:#667085;margin-top:8px}footer{text-align:center;color:#667085;font-size:12px;padding:20px 20px 35px}@media(max-width:800px){main{display:block}nav{position:static;margin-bottom:20px}article{padding:22px}h1{font-size:23px}}@media print{nav{display:none}main{display:block;margin:0;padding:0}article{border:0;padding:0}header{padding:10px 0}figure img{max-height:500px}h2{break-after:avoid}figure{break-inside:avoid}a{color:inherit}}
</style></head><body><header><img alt="DavDisk" src="data:image/png;base64,__ICON__"><div><strong>DavDisk</strong><small>中文使用说明 · 1.2.0 · 可离线阅读</small></div></header><main><nav><strong>目录</strong>__TOC__</nav><article>__BODY__</article></main><footer>截图为演示数据。阅读本文件不需要网络连接；外部下载链接需要联网。</footer></body></html>'''
    result = template.replace('__ICON__', icon).replace('__TOC__', ''.join(toc)).replace('__BODY__', '\n'.join(blocks))
    target = DOCS / '使用说明.html'
    target.write_text(result, encoding='utf-8')
    print(f'Chinese offline guide generated: {target.name} ({target.stat().st_size} bytes)')


if __name__ == '__main__':
    main()
