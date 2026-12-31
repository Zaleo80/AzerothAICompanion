"""Build a compact, version-specific table from the retained public CSV snapshots."""
import csv
import hashlib
import json
import pathlib
import sys

root = pathlib.Path(sys.argv[1])
build = '12.1.7.71586'
inputs = {
    'SkillLine': ('SkillLine.csv', '883C81F20DF80CAF97C49264B6C80370A2049EAAD5FF5F3DE744ECAA2C79FB45', 1798077469),
    'SkillLineAbility': ('SkillLineAbility.csv', '876B8AC13739BC41FB3D4423E2B5C75D75194E5AB9CB5D10758C10FCFE4D71F5', 1798077490),
    'SpellName': ('SpellName-full.csv', 'CB639FF27E63C2FC3357D90ABFD51C541346DAE952ACD9C47B0ECC4AFCCF7FDF', 1798077503),
}
sources = []


def rows(table):
    filename, digest, retrieved = inputs[table]
    path = root / filename
    if hashlib.sha256(path.read_bytes()).hexdigest().upper() != digest:
        raise ValueError(f'Unexpected {table} input')
    sources.append(dict(url=f'https://wago.tools/db2/{table}/csv?build={build}', sha256=digest, retrievedAt=retrieved))
    with path.open(encoding='utf-8-sig', newline='') as stream:
        yield from csv.DictReader(stream)


parents = {r['ID']: r['ParentSkillLineID'] for r in rows('SkillLine')}
abilities = [r for r in rows('SkillLineAbility') if r['SkillLine'] in ('182', '186')
             and parents.get(r['SkillupSkillLineID']) == r['SkillLine']
             and 0 < int(r['MinSkillLineRank']) < int(r['TrivialSkillLineRankHigh'])
             and int(r['NumSkillUps']) > 0 and not any(int(r[k]) for k in ('ClassMask','RaceMasks_0','RaceMasks_1'))]
ids = {r['Spell'] for r in abilities}
names = {r['ID']: r['Name_lang'] for r in rows('SpellName') if r['ID'] in ids}
limits = [dict(skill=int(r['SkillupSkillLineID']), spell=int(r['Spell']), name=names[r['Spell']],
               minimum=int(r['MinSkillLineRank']), trivial=int(r['TrivialSkillLineRankHigh'])) for r in abilities]
target = pathlib.Path(__file__).resolve().parents[1] / 'vendor/retail/skill-limits.json'
target.write_text(json.dumps(dict(build=build, sources=sources, limits=limits), indent=2)+'\n', encoding='utf-8', newline='\n')
