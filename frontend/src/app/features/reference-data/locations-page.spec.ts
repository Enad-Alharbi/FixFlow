import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideTestTranslations } from '../../core/i18n/testing';
import { LocationsPage, buildTree } from './locations-page';
import { LocationItem, referenceUrl } from './reference.api';

const row = (id: string, parentId: string | null, name = id): LocationItem => ({
  id,
  parentId,
  name,
  isActive: true,
});
const rows = [row('b1', null), row('f1', 'b1'), row('r1', 'f1'), row('b2', null)];

describe('buildTree', () => {
  it('nests rows under their parents with their depth', () => {
    const tree = buildTree(rows);

    expect(tree.map((n) => n.item.id)).toEqual(['b1', 'b2']);
    const room = tree[0].children[0].children[0];
    expect([room.item.id, room.depth, room.children]).toEqual(['r1', 3, []]);
  });
});

describe('LocationsPage', () => {
  it('offers "Add floor/room" down to rooms only, and Delete only for empty places', async () => {
    TestBed.configureTestingModule({
      imports: [LocationsPage],
      providers: [provideTestTranslations(), provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(LocationsPage);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController)
      .expectOne((r) => r.url === referenceUrl('locations'))
      .flush(rows);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const buttons = (label: string) =>
      [...el.querySelectorAll('button')].filter((b) => b.textContent?.trim() === label).length;
    expect(buttons('Add floor')).toBe(2); // both buildings
    expect(buttons('Add room')).toBe(1); // the one floor
    expect(buttons('Delete')).toBe(2); // the room and the empty building b2
  });
});
