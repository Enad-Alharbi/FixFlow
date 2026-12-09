import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideTestTranslations } from '../../core/i18n/testing';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { RequestDetail } from './request-detail';
import {
  CommentItem,
  REQUESTS_URL,
  RequestAction,
  RequestDetails,
  TECHNICIANS_URL,
} from './requests.api';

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
    technician: null,
    createdAt: '2026-11-29T08:00:00Z',
    updatedAt: '2026-11-29T08:00:00Z',
    rowVersion: 'AAAAAAAAB9E=',
    actions,
    assignments: [],
    history: [],
    resolvedAt: null,
    closedAt: null,
    rating: null,
  }) satisfies RequestDetails;

const TECHNICIANS = [{ id: 't1', displayName: 'Tom', openCount: 2 }];
const COMMENTS: CommentItem[] = [
  {
    id: 'c1',
    author: { id: 'u1', displayName: 'Rita', removed: false },
    body: 'When will you come?',
    isInternal: false,
    createdAt: '2026-11-29T09:00:00Z',
    deleted: false,
    canDelete: true,
    attachments: [],
  },
];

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
    // The conversation loads its messages once the request is there; answer it like the technicians below.
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
    http.match(`${REQUESTS_URL}/${request.id}/comments`).forEach((r) => r.flush(COMMENTS));
    // The assign panel (Supervisors) loads the technicians once it renders; answer it, or whenStable never settles.
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
    http.match(TECHNICIANS_URL).forEach((r) => r.flush(TECHNICIANS));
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

  it('assigns the chosen technician with the version on screen, showing each workload', async () => {
    const { el, http, fixture } = await open(details(['triage', 'assign']));

    const select = el.querySelector<HTMLSelectElement>('app-assign-panel select')!;
    expect([...select.options].map((o) => o.textContent?.trim())).toEqual([
      'Choose…',
      'Tom (2 open)',
    ]);
    select.value = 't1';
    select.dispatchEvent(new Event('change'));
    el.querySelector<HTMLButtonElement>('app-assign-panel button[type=submit]')!.click();
    await fixture.whenStable();

    const sent = http.expectOne(`${REQUESTS_URL}/r1/assign`);
    expect(sent.request.body).toEqual({ technicianId: 't1', rowVersion: 'AAAAAAAAB9E=' });
    sent.flush({
      ...details(['triage', 'assign'], 'Assigned'),
      technician: { id: 't1', displayName: 'Tom', removed: false },
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('app-status-badge')?.textContent?.trim()).toBe('Assigned');
  });

  it('starts work with one press, and asks for a note before resolving', async () => {
    const { el, http, fixture, buttons } = await open(details(['start'], 'Assigned'));
    expect(buttons()).toEqual(['Start work']);

    el.querySelector<HTMLButtonElement>('app-move-panel button')!.click();
    await fixture.whenStable();
    const start = http.expectOne(`${REQUESTS_URL}/r1/transitions`);
    expect(start.request.body).toEqual({ action: 'start', note: null });
    start.flush(details(['resolve'], 'InProgress'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('app-status-badge')?.textContent?.trim()).toBe('In progress');

    // Resolve opens the note form; an empty note is stopped here, not sent.
    el.querySelector<HTMLButtonElement>('app-move-panel button')!.click();
    fixture.detectChanges();
    const form = el.querySelector<HTMLFormElement>('app-move-panel form')!;
    form.requestSubmit();
    fixture.detectChanges();
    http.expectNone(`${REQUESTS_URL}/r1/transitions`);
    expect(form.textContent).toContain('Write a short note.');

    const note = form.querySelector('textarea')!;
    note.value = 'Replaced the washer.';
    note.dispatchEvent(new Event('input'));
    form.requestSubmit();
    await fixture.whenStable();
    expect(http.expectOne(`${REQUESTS_URL}/r1/transitions`).request.body).toEqual({
      action: 'resolve',
      note: 'Replaced the washer.',
    });
  });

  it('lets the requester rate a closed request once', async () => {
    const { el, http, fixture } = await open(details(['rate'], 'Closed'));

    el.querySelector<HTMLInputElement>('app-rating-panel input[value="4"]')!.click();
    fixture.detectChanges();
    el.querySelector<HTMLFormElement>('app-rating-panel form')!.requestSubmit();
    await fixture.whenStable();

    const sent = http.expectOne(`${REQUESTS_URL}/r1/rating`);
    expect(sent.request.body).toEqual({ stars: 4, comment: null });
    sent.flush({
      ...details([], 'Closed'),
      rating: { stars: 4, comment: null, ratedAt: '2026-11-30T08:00:00Z' },
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('app-rating-panel form')).toBeNull();
    expect(el.querySelector('app-rating-panel .stars')?.getAttribute('aria-label')).toBe(
      '4 out of 5',
    );
  });

  it('shows the conversation and adds a message to it', async () => {
    const { el, http, fixture } = await open(details(['comment'], 'Assigned'));
    const convo = el.querySelector('app-conversation')!;
    expect(convo.querySelector('.body')?.textContent?.trim()).toBe('When will you come?');

    convo.querySelector<HTMLFormElement>('form')!.requestSubmit(); // empty: stopped here
    fixture.detectChanges();
    http.expectNone(`${REQUESTS_URL}/r1/comments`);

    const box = convo.querySelector('textarea')!;
    box.value = ' Tomorrow at 9. ';
    box.dispatchEvent(new Event('input'));
    convo.querySelector<HTMLFormElement>('form')!.requestSubmit();
    await fixture.whenStable();
    const sent = http.expectOne(`${REQUESTS_URL}/r1/comments`);
    const form = sent.request.body as FormData;
    expect([form.get('body'), form.get('internal'), form.getAll('files')]).toEqual([
      'Tomorrow at 9.',
      'false',
      [],
    ]);
    sent.flush({ ...COMMENTS[0], id: 'c2', body: 'Tomorrow at 9.' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect([...convo.querySelectorAll('.body')].map((b) => b.textContent?.trim())).toEqual([
      'When will you come?',
      'Tomorrow at 9.',
    ]);
    expect(box.value).toBe('');
  });

  it('keeps a finished request read-only', async () => {
    const { el } = await open(details([], 'Closed'));
    expect(el.querySelector('app-conversation form')).toBeNull();
    expect(el.querySelector('app-conversation')?.textContent).toContain(
      'You can read this conversation, but not add to it.',
    );
  });

  it('sends a files-only message and stops an oversized file before sending', async () => {
    const { el, http, fixture } = await open(details(['comment'], 'Assigned'));
    const convo = el.querySelector('app-conversation')!;
    const picker = convo.querySelector<HTMLInputElement>('input[type=file]')!;
    const choose = (file: File) => {
      Object.defineProperty(picker, 'files', { value: [file], configurable: true });
      picker.dispatchEvent(new Event('change'));
      fixture.detectChanges();
    };

    choose(new File([new Uint8Array(10 * 1024 * 1024 + 1)], 'huge.png', { type: 'image/png' }));
    expect(convo.querySelector('[role=alert]')?.textContent).toContain('larger than 10 MB');
    expect(convo.querySelector('.chosen')).toBeNull();

    const pdf = new File([new TextEncoder().encode('%PDF-1.7')], 'report.pdf', {
      type: 'application/pdf',
    });
    choose(pdf);
    expect(convo.querySelector('.chosen .name')?.textContent?.trim()).toBe('report.pdf');

    convo.querySelector<HTMLFormElement>('form')!.requestSubmit(); // no text, but a file: allowed
    await fixture.whenStable();
    const sent = http.expectOne(`${REQUESTS_URL}/r1/comments`);
    expect((sent.request.body as FormData).getAll('files')).toEqual([pdf]);
    sent.flush({
      ...COMMENTS[0],
      id: 'c2',
      body: '',
      attachments: [{ id: 'a1', fileName: 'report.pdf', contentType: 'application/pdf', size: 8 }],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(convo.querySelector('.chosen')).toBeNull();
    expect(convo.querySelector('app-message-files .tile')?.getAttribute('aria-label')).toBe(
      'Preview report.pdf',
    );
  });
});
