"""Copies of lan's scripts for the compile check (gen/): Unity 6 renamed Rigidbody.velocity, drag and
angularDrag to linearVelocity, linearDamping and angularDamping; the UnityEngine 2021.3 reference
assemblies from NuGet only know the old names. Run by check.sh before every build."""
import os
here = os.path.dirname(os.path.abspath(__file__))
src = os.path.join(here, '../../../Assets/Scripts')
os.makedirs(os.path.join(here, 'gen'), exist_ok=True)
RENAMES = [('linearVelocity', 'velocity'), ('linearDamping', 'drag'), ('angularDamping', 'angularDrag')]
for name in ('CarController.cs', 'RaceManager.cs', 'CityBuilder.cs'):
    s = open(os.path.join(src, name), encoding='utf-8').read()
    for a, b in RENAMES: s = s.replace(a, b)
    open(os.path.join(here, 'gen', name), 'w', encoding='utf-8').write(s)
