import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideTestTranslations } from '../../core/i18n/testing';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { RequestDetail } from './request-detail';
import { REQUESTS_URL, RequestAction, RequestDetails } from './requests.api';

const details = (actions: RequestAction[], status: RequestDetails['status'] = 'Submitted') =>
  ({
    id: 'r1',
    number: 7,
    title: 'Leaking tap',
    description: 'Drips all day.',
    status,
    suggestedPriority: 'Medium',
    priority: null,
    categoryId: 'c1',
    categoryName: 'Plumbing',
    locationId: null,
    locationPath: [],
    requester: { id: 'u1', displayName: 'Rita', removed: false },
    createdAt: '2026-11-29T08:00:00Z',
    updatedAt: '2026-11-29T08:00:00Z',
    rowVersion: 'AAAAAAAAB9E=',
    actions,
  }) satisfies RequestDetails;

describe('RequestDetail', () => {
  async function open(request: RequestDetails, confirmed = true) {
    const ask = vi.fn(async () => confirmed);
    TestBed.configureTestingModule({
      imports: [RequestDetail],
      providers: [
        provideTestTranslations(),
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: Confirm, useValue: { ask } },
      ],
    });
    const fixture = TestBed.createComponent(RequestDetail);
    fixture.componentRef.setInput('id', request.id);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(`${REQUESTS_URL}/${request.id}`).flush(request);
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const buttons = () =>
      [...el.querySelectorAll('aside button')].map((b) => b.textContent?.trim());
    return { fixture, el, http, ask, buttons };
  }

  it('offers only the actions the server allows', async () => {
    expect((await open(details(['edit', 'cancel']))).buttons()).toEqual([
      'Edit request',
      'Cancel request',
    ]);
    TestBed.resetTestingModule();
    expect((await open(details(['triage']))).buttons()).toEqual([
      'Set priority, category or place',
    ]);
    TestBed.resetTestingModule();
    const done = await open(details([], 'Cancelled'));
    expect(done.buttons()).toEqual([]);
    expect(done.el.querySelector('.rail')).toBeNull(); // Cancelled is off the progress path
  });

  it('cancels only after the confirmation', async () => {
    const { el, http, ask, fixture } = await open(details(['edit', 'cancel']));
    const cancelButton = [...el.querySelectorAll<HTMLButtonElement>('aside button')].find(
      (b) => b.textContent?.trim() === 'Cancel request',
    )!;

    cancelButton.click();
    await fixture.whenStable();

    expect(ask).toHaveBeenCalled();
    const sent = http.expectOne(`${REQUESTS_URL}/r1/cancel`);
    expect(sent.request.method).toBe('POST');
    sent.flush(details([], 'Cancelled'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('app-status-badge')?.textContent?.trim()).toBe('Cancelled');
  });
});
