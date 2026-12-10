"""Read-only release checks against the actual compressed MSI's File table."""
import msilib
import sys
from pathlib import Path


def rows(db, query):
    view = db.OpenView(query)
    view.Execute(None)
    while record := view.Fetch():
        yield [record.GetString(i) for i in range(1, record.GetFieldCount()+1)]
    view.Close()


def managed_paths(directories, components, files):
    dirs = {key: (parent, name.split(':', 1)[0].split('|')[-1]) for key, parent, name in directories}
    owners = dict(components)
    for key, component, name in files:
        parts = [name.split('|')[-1]]
        current = owners[component]
        seen = set()
        while current != 'INSTALLDIR':
            assert current and current not in seen, 'File outside INSTALLDIR or directory cycle: ' + key
            seen.add(current)
            current, directory = dirs[current]
            if directory != '.':
                parts.append(directory)
        assert all(p not in ('', '.', '..') and not any(c in p for c in '/\\:') for p in parts)
        yield key, '/'.join(reversed(parts))


def payload(db):
    return dict(managed_paths(rows(db, 'SELECT `Directory`,`Directory_Parent`,`DefaultDir` FROM `Directory`'),
                              rows(db, 'SELECT `Component`,`Directory_` FROM `Component`'),
                              rows(db, 'SELECT `File`,`Component_`,`FileName` FROM `File`')))


def check_user_data(paths):
    for p in paths:
        assert p.casefold() != 'settings.txt' and p.split('/')[0].casefold() != 'captures', 'MSI manages user data: ' + p


if __name__ == '__main__':
    db = msilib.OpenDatabase(str(Path(sys.argv[1]).absolute()), msilib.MSIDBOPEN_READONLY)
    paths = payload(db).values()
    names = [p.rsplit('/', 1)[-1].lower() for p in paths]
    bad = [n for n in names if n.endswith('.dll') and n.startswith(('msvcp','msvcr','vcruntime','concrt','ucrtbase','api-ms-win-crt'))]
    assert not bad, f'App-local Microsoft CRT files in package: {bad}'
    conditions = list(rows(db, 'SELECT `Condition`,`Description` FROM `LaunchCondition`'))
    checks = {'CRT_CXX': 'msvcp140.dll', 'CRT_CXX1': 'msvcp140_1.dll', 'CRT_VC': 'vcruntime140.dll', 'CRT_VC1': 'vcruntime140_1.dll', 'CRT_CONCRT': 'concrt140.dll'}
    searches = dict(rows(db, 'SELECT `Property`,`Signature_` FROM `AppSearch`'))
    signatures = {sig: (name, version) for sig, name, version in rows(db, 'SELECT `Signature`,`FileName`,`MinVersion` FROM `Signature`')}
    locators = list(rows(db, 'SELECT `Signature_`,`Path`,`Depth` FROM `DrLocator`'))
    assert [searches['CRT_INSTALLED'], '2', r'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', '18'] in list(
        rows(db, 'SELECT `Signature_`,`Root`,`Key`,`Name`,`Type` FROM `RegLocator`'))
    for prop, dll in checks.items():
        assert signatures[searches[prop]] == (dll, '14.44.35229.0') and [searches[prop], '[System64Folder]', '0'] in locators
    assert any(c == '(Installed AND REMOVE="ALL") OR (CRT_INSTALLED="#1" AND CRT_CXX AND CRT_CXX1 AND CRT_VC AND CRT_VC1 AND CRT_CONCRT)' and 'https://aka.ms/' in message for c, message in conditions)
    assert 'ocr-runtime/site/cv2/cv2.pyd' in paths
    assert 'third-party/opencv-md/OpenCV-LICENSE' in paths
    assert not any('ffmpeg' in name for name in names)
    print('PASS: no packaged CRT or FFmpeg DLLs; five x64 DLL/version checks and the x64 registration gate present.')
    check_user_data(paths)
    print(f'PASS: {len(paths)} MSI target paths checked; no user-data files.')
    assert list(rows(db, "SELECT `Value` FROM `Property` WHERE `Property`='ProductVersion'")) == [['1.1.1']]
    assert list(rows(db, "SELECT `Type`,`Source`,`Target` FROM `CustomAction` WHERE `Action`='CopyManagedUpgradeFiles'")) == [['51', 'REINSTALLMODE', 'amus']]
    for table in ('InstallUISequence', 'InstallExecuteSequence'):
        actions = {name: (int(seq), cond) for name, seq, cond in rows(db, f'SELECT `Action`,`Sequence`,`Condition` FROM `{table}`')}
        assert actions['AppSearch'][0] < actions['LaunchConditions'][0]
        position, condition = actions['CopyManagedUpgradeFiles']
        assert condition == 'OLDER AND NOT Installed'
        assert actions['FindRelatedProducts'][0] < position < actions['CostInitialize'][0]
    assert actions['InstallInitialize'][0] < actions['RemoveExistingProducts'][0] < actions['ProcessComponents'][0]
    print('PASS: upgrade forces managed file copies before costing in both UI and silent execution.')
    prop = 'SCREENSHOT_ACCEPT_MS_CODE'
    props = dict(rows(db, 'SELECT `Property`,`Value` FROM `Property`'))
    assert prop not in props and prop in props['SecureCustomProperties'].split(';')
    assert actions['RequireMsCodeConsent'][1] == f'NOT Installed AND {prop}<>"1"'
    assert actions['RequireMsCodeConsent'][0] < actions['CostInitialize'][0]
    ui = {name: (int(seq), cond) for name, seq, cond in rows(db, 'SELECT `Action`,`Sequence`,`Condition` FROM `InstallUISequence`')}
    assert ui['MicrosoftCode'][1] == 'NOT Installed' and ui['MicrosoftCode'][0] < ui['ExecuteAction'][0]
    assert list(rows(db, 'SELECT `Property`,`Value` FROM `CheckBox`')) == [[prop, '1']]
    assert ['Install', 'EndDialog', 'Return', prop+'="1"'] in list(rows(db, 'SELECT `Control_`,`Event`,`Argument`,`Condition` FROM `ControlEvent`'))
    assert ['Cancel', 'EndDialog', 'Exit', '1'] in list(rows(db, 'SELECT `Control_`,`Event`,`Argument`,`Condition` FROM `ControlEvent`'))
    assert list(rows(db, "SELECT `Type` FROM `CustomAction` WHERE `Action`='RequireMsCodeConsent'")) == [['19']]
    assert list(rows(db, 'SELECT `Action`,`Condition`,`Sequence` FROM `AdminExecuteSequence`')) == [['BlockAdminImage','1','1']]
    assert 'third-party/MICROSOFT-CODE-TERMS.txt' in paths
    print('PASS: explicit consent required before new interactive and unattended installs; no admin image.')
