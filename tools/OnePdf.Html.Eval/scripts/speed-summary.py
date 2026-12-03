import csv, statistics, sys, collections
rows = list(csv.DictReader(open(sys.argv[1])))
per = collections.defaultdict(list)
for r in rows:
    if int(r['html_files']) < 1:
        continue
    per[(r['converter'], r['category'], r['file'])].append((float(r['seconds']), int(r['peak_kb']), int(r['pages'])))
def agg(conv, cat=None):
    ms, mb = [], []
    for (c, k, f), v in per.items():
        if c != conv or (cat and k != cat):
            continue
        sec = statistics.median(x[0] for x in v); kb = statistics.median(x[1] for x in v); p = v[0][2]
        ms.append(1000 * sec / max(p, 1)); mb.append(kb / 1024)
    return ms, mb
failed = collections.Counter(r['converter'] for r in rows if int(r['html_files']) < 1)
print('converter,files,ms_per_page_median,ms_per_page_mean,peak_mb_median,peak_mb_max,runs_without_output')
for conv in ('onepdf-html', 'pdf2htmlEX'):
    ms, mb = agg(conv)
    if ms:
        print(f'{conv},{len(ms)},{statistics.median(ms):.1f},{statistics.mean(ms):.1f},{statistics.median(mb):.0f},{max(mb):.0f},{failed[conv]}')
