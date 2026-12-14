from prepare import D, HERE, read
import json

def group(file):return read(D/(file+'.csv'))
def pack():
    data={}
    for panel in 'ZU':
        data[panel]={}
        for x in group(panel+'_benchmarks'):
            if x['name']!='Proposed' and x['fill']!='base':continue
            key=x['name'] if x['fill']=='base' else x['fill']
            data[panel][key]=dict(summary=x,days={},trades={})
        for x in group(panel+'_daily'):
            if x['name']!='Proposed' and x['fill']!='base':continue
            key=x['name'] if x['fill']=='base' else x['fill']
            data[panel][key]['days'][x['day']]=[int(x['net']),int(x['trades'])]
        for x in group(panel+'_trades'):
            if x['name']!='Proposed' and x['scenario']!='base':continue
            key=x['name'] if x['scenario']=='base' else x['scenario']
            data[panel][key]['trades'].setdefault(x['day'],[]).append([x[k] for k in 'id grade side time entry end fill reason pnl net'.split()])
        for name,info in data[panel].items():
            assert sum(row[0] for row in info['days'].values())==int(info['summary']['net'])
            assert sum(len(sub) for sub in info['trades'].values())==int(info['summary']['trades'])
    data['features']={}
    reasons={r['id']:r['decision'] for r in group('decisions')}
    for x in group('Z_features'):
        data['features'].setdefault(x['day'],[]).append([x[k] for k in 'id time grade side box100 separation pace6'.split()]+[reasons[x['id']]])
    data['targets']=[r for r in group('nearby') if r['sep']=='10' and r['box']=='10']
    return data

if __name__=='__main__':
    page=(HERE/'template.html').read_text().replace('/*DATA*/',json.dumps(pack(),separators=(',',':')))
    (D/'index.html').write_text(page)
