import uuid, glob, os

projects = sorted(glob.glob('src/*/*.csproj') + glob.glob('tests/*/*.csproj'))
lines = []
lines.append('')
lines.append('Microsoft Visual Studio Solution File, Format Version 12.00')
lines.append('# Visual Studio Version 17')
lines.append('VisualStudioVersion = 17.0.31903.59')
lines.append('MinimumVisualStudioVersion = 10.0.40219.1')
ids = {}
for p in projects:
    name = os.path.splitext(os.path.basename(p))[0]
    gid = str(uuid.uuid5(uuid.NAMESPACE_DNS, name)).upper()
    ids[p] = gid
    rel = p.replace('/', '\\')
    lines.append(f'Project("{{9A19103F-16F7-4668-BE54-9A1E7A4F7556}}") = "{name}", "{rel}", "{{{gid}}}"')
    lines.append('EndProject')
lines.append('Global')
lines.append('\tGlobalSection(SolutionConfigurationPlatforms) = preSolution')
lines.append('\t\tDebug|Any CPU = Debug|Any CPU')
lines.append('\t\tRelease|Any CPU = Release|Any CPU')
lines.append('\tEndGlobalSection')
lines.append('\tGlobalSection(ProjectConfigurationPlatforms) = postSolution')
for p in projects:
    gid = ids[p]
    for cfg in ('Debug', 'Release'):
        lines.append(f'\t\t{{{gid}}}.{cfg}|Any CPU.ActiveCfg = {cfg}|Any CPU')
        lines.append(f'\t\t{{{gid}}}.{cfg}|Any CPU.Build.0 = {cfg}|Any CPU')
lines.append('\tEndGlobalSection')
lines.append('\tGlobalSection(SolutionProperties) = preSolution')
lines.append('\t\tHideSolutionNode = FALSE')
lines.append('\tEndGlobalSection')
lines.append('EndGlobal')
lines.append('')
open('Factory.sln', 'w', encoding='utf-8-sig', newline='\r\n').write('\n'.join(lines))
print(f'wrote {len(projects)} projects')
