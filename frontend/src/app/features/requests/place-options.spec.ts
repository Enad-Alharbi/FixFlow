import { placeOptions } from './place-options';

describe('placeOptions', () => {
  it('lists places in tree order with their full path', () => {
    const rows = [
      { id: 'b', parentId: null, name: 'Annex', isActive: true },
      { id: 'f', parentId: 'm', name: 'Floor 1', isActive: true },
      { id: 'm', parentId: null, name: 'Main', isActive: true },
      { id: 'r', parentId: 'f', name: 'Room 101', isActive: true },
      { id: 'x', parentId: 'gone', name: 'Orphan', isActive: true },
    ];
    expect(placeOptions(rows)).toEqual([
      { id: 'b', label: 'Annex' },
      { id: 'm', label: 'Main' },
      { id: 'f', label: 'Main › Floor 1' },
      { id: 'r', label: 'Main › Floor 1 › Room 101' },
    ]);
  });
});
