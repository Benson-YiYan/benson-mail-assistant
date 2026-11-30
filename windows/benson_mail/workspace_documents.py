"""Render workspace document data without running code from the model."""
import csv
from io import BytesIO, StringIO
import math
from pathlib import Path
import re
from xml.sax.saxutils import escape, quoteattr
from zipfile import ZIP_DEFLATED, ZipFile

FORMATS = {'.txt', '.md', '.csv', '.docx', '.xlsx', '.pptx'}
OFFICE = 'http://schemas.openxmlformats.org/'


def _xml(value):
    return escape(re.sub(r'[\x00-\x08\x0b\x0c\x0e-\x1f\ud800-\udfff\ufffe\uffff]', '', str(value)))


def _rows(value):
    if not isinstance(value, list) or len(value) > 5000:
        raise ValueError('Provide up to 5000 rows.')
    for row in value:
        if not isinstance(row, list) or len(row) > 128 or any(
                type(cell) not in (str, int, float, bool, type(None)) or
                isinstance(cell, float) and not math.isfinite(cell) for cell in row):
            raise ValueError('Provide rows of text, numbers or booleans.')
    return value


def _package(main, subtype, parts, overrides=()):
    def relationships(rows):
        return f'<Relationships xmlns="{OFFICE}package/2006/relationships">' + ''.join(
            f'<Relationship Id="rId{i}" Type="{OFFICE}officeDocument/2006/relationships/{kind}" Target={quoteattr(target)}/>'
            for i, (kind, target) in enumerate(rows, 1)) + '</Relationships>'
    content = f'<Types xmlns="{OFFICE}package/2006/content-types">' + (
        '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
        '<Default Extension="xml" ContentType="application/xml"/>')
    for name, kind in [(main, subtype), *overrides]:
        content += f'<Override PartName="/{name}" ContentType="application/vnd.openxmlformats-officedocument.{kind}+xml"/>'
    out = BytesIO()
    with ZipFile(out, 'w', ZIP_DEFLATED) as archive:
        archive.writestr('[Content_Types].xml', content + '</Types>')
        archive.writestr('_rels/.rels', relationships([('officeDocument', main)]))
        for name, value in parts.items():
            archive.writestr(name, relationships(value) if name.endswith('.rels') else value)
    return out.getvalue()


def render(filename, content):
    suffix = Path(filename).suffix.lower()
    if suffix in ('.md', '.txt', '.docx'):
        if not isinstance(content, str) or len(content) > 160000:
            raise ValueError('Provide document text of up to 160000 characters.')
        if suffix != '.docx':
            return content.encode('utf-8')
        def paragraph(line):
            heading = re.fullmatch(r'(#{1,6})\s+(.+)', line)
            style = f'<w:pPr><w:pStyle w:val="Heading{len(heading[1])}"/></w:pPr>' if heading else ''
            return f'<w:p>{style}<w:r><w:t xml:space="preserve">{_xml(heading[2] if heading else line)}</w:t></w:r></w:p>'
        main = 'word/document.xml'
        ns = f'{OFFICE}wordprocessingml/2006/main'
        styles = f'<w:styles xmlns:w="{ns}">' + ''.join(f'<w:style w:type="paragraph" w:styleId="Heading{i}"><w:name w:val="heading {i}"/><w:rPr><w:b/><w:sz w:val="{34-i*2}"/></w:rPr></w:style>' for i in range(1,7)) + '</w:styles>'
        return _package(main, 'wordprocessingml.document.main', {
            main: f'<w:document xmlns:w="{ns}"><w:body>'+ ''.join(map(paragraph, content.split('\n'))) + '</w:body></w:document>',
            'word/styles.xml': styles, 'word/_rels/document.xml.rels': [('styles','styles.xml')]
        }, [('word/styles.xml','wordprocessingml.styles')])
    if suffix == '.pptx':
        if not isinstance(content, list) or not 1 <= len(content) <= 40:
            raise ValueError('Provide 1–40 slides.')
        if any(not isinstance(slide, dict) or not isinstance(slide.get('title'), str)
               or not 1 <= len(slide['title']) <= 100 or not isinstance(slide.get('bullets'), list)
               or len(slide['bullets']) > 8 or any(not isinstance(line, str) or len(line) > 160
               for line in slide['bullets']) for slide in content):
            raise ValueError('Each slide needs a short title and up to 8 short bullet points.')
        from pptx import Presentation
        from pptx.util import Inches, Pt
        deck = Presentation()
        deck.slide_width = Inches(13.333)
        deck.slide_height = Inches(7.5)
        for item in content:
            slide = deck.slides.add_slide(deck.slide_layouts[6])
            title = slide.shapes.add_textbox(Inches(.85), Inches(.55), Inches(11.65), Inches(1.2)).text_frame
            title.word_wrap = True
            title.text = item['title']
            title.paragraphs[0].font.size = Pt(30)
            title.paragraphs[0].font.bold = True
            body = slide.shapes.add_textbox(Inches(.95), Inches(1.9), Inches(11.4), Inches(5)).text_frame
            body.word_wrap = True
            for index, line in enumerate(item['bullets']):
                paragraph = body.add_paragraph() if index else body.paragraphs[0]
                paragraph.text = '•  ' + line
                paragraph.font.size = Pt(19)
                paragraph.space_after = Pt(7)
        out = BytesIO()
        deck.save(out)
        return out.getvalue()
    if suffix == '.csv':
        out = StringIO(newline='')
        csv.writer(out).writerows([["'" + c if isinstance(c, str) and c.lstrip().startswith(('=', '+', '-', '@')) else c for c in row] for row in _rows(content)])
        return out.getvalue().encode('utf-8-sig')
    if suffix != '.xlsx' or not isinstance(content, list) or not 1 <= len(content) <= 12:
        raise ValueError('Choose TXT, Markdown, CSV, Word or Excel; Excel needs 1–12 worksheets.')
    sheets, relations, parts, overrides, names = [], [], {}, [], set()
    ns = f'{OFFICE}spreadsheetml/2006/main'
    def column(n):
        result = ''
        while n:
            n, digit = divmod(n - 1, 26)
            result = chr(65 + digit) + result
        return result
    for i, sheet in enumerate(content, 1):
        name = sheet.get('name') if isinstance(sheet, dict) else None
        if not isinstance(name, str) or not name.strip() or len(name) > 31 or name.casefold() in names or re.search(r'[\[\]:*?/\\\x00-\x1f]', name) or name.startswith("'") or name.endswith("'"):
            raise ValueError('Use distinct valid Excel worksheet names.')
        names.add(name.casefold())
        sheets.append(f'<sheet name={quoteattr(name)} sheetId="{i}" r:id="rId{i}"/>')
        target = f'worksheets/sheet{i}.xml'; filename = 'xl/' + target
        relations.append(('worksheet', target)); overrides.append((filename, 'spreadsheetml.worksheet'))
        rows = []
        for y, row in enumerate(_rows(sheet.get('rows')), 1):
            cells = []
            for x, cell in enumerate(row, 1):
                if cell is None: continue
                address = column(x) + str(y)
                if isinstance(cell, str):
                    cells.append(f'<c r="{address}" t="inlineStr"><is><t xml:space="preserve">{_xml(cell[:32767])}</t></is></c>')
                else:
                    value = int(cell) if type(cell) is bool else cell
                    cells.append(f'<c r="{address}" t="{"b" if type(cell) is bool else "n"}"><v>{value}</v></c>')
            rows.append(f'<row r="{y}">'+''.join(cells)+'</row>')
        parts[filename] = f'<worksheet xmlns="{ns}"><sheetData>'+''.join(rows)+'</sheetData></worksheet>'
    main = 'xl/workbook.xml'
    parts[main] = f'<workbook xmlns="{ns}" xmlns:r="{OFFICE}officeDocument/2006/relationships"><sheets>'+''.join(sheets)+'</sheets></workbook>'
    parts['xl/_rels/workbook.xml.rels'] = relations
    return _package(main, 'spreadsheetml.sheet.main', parts, overrides)
