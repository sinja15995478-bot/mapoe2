import tempfile
from pathlib import Path
import shutil
import json
import update_prices as p

with tempfile.TemporaryDirectory() as d:
    files = ['manifest.json', 'currencies.json', 'stash_prices.json']
    for name in files:
        shutil.copy(Path(p.DATA_DIR)/name, d)
    p.DATA_DIR = d
    before = [(Path(d)/n).read_bytes() for n in files]
    p.fetch_json = lambda url: {}
    try:
        p.main()
        raise AssertionError('missing quote accepted')
    except RuntimeError:
        assert before == [(Path(d)/n).read_bytes() for n in files]
    p.fetch_json = lambda url: {'core':{'rates':{'exalted':300}}}
    p.main()
    assert json.loads((Path(d)/'currencies.json').read_text('utf8'))['divineToExalted']==300
    assert all((Path(d)/n).with_suffix('.bak').exists() for n in files)
    print('PASS: missing quote, valid quote, backups')
