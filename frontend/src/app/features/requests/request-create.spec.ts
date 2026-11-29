import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideTestTranslations } from '../../core/i18n/testing';
import { referenceUrl } from '../reference-data/reference.api';
import { RequestCreate } from './request-create';
import { REQUESTS_URL } from './requests.api';

describe('RequestCreate', () => {
  async function setup() {
    TestBed.configureTestingModule({
      imports: [RequestCreate],
      providers: [
        provideTestTranslations(),
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
      ],
    });
    const fixture = TestBed.createComponent(RequestCreate);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http
      .expectOne(referenceUrl('categories'))
      .flush([{ id: 'c1', name: 'Plumbing', isActive: true }]);
    http.expectOne(referenceUrl('locations')).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const submit = async () => {
      el.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    const type = (selector: string, value: string) => {
      const input = el.querySelector<HTMLInputElement>(selector)!;
      input.value = value;
      input.dispatchEvent(new Event(input.tagName === 'SELECT' ? 'change' : 'input'));
    };
    return { fixture, el, http, submit, type };
  }

  it('shows the same checks as the API and sends nothing while they fail', async () => {
    const { el, http, submit } = await setup();

    await submit();

    const errors = [...el.querySelectorAll('.field-error')].map((e) => e.textContent?.trim());
    expect(errors).toEqual([
      'Enter a title of 3 to 200 characters.',
      'Describe the problem (up to 4000 characters).',
      'Choose a category.',
    ]);
    http.expectNone(REQUESTS_URL);
  });

  it("shows the server's field error under its field", async () => {
    const { el, http, submit, type, fixture } = await setup();
    type('input[formcontrolname=title]', 'Leaking tap');
    type('textarea', 'Drips all day.');
    type('select[formcontrolname=categoryId]', 'c1');

    await submit();
    const sent = http.expectOne(REQUESTS_URL);
    expect(sent.request.body).toEqual({
      title: 'Leaking tap',
      description: 'Drips all day.',
      categoryId: 'c1',
      locationId: null,
      suggestedPriority: 'Medium',
    });
    sent.flush(
      { code: 'validation.failed', errors: { categoryId: ['request.category_invalid'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.querySelector('.field-error')?.textContent?.trim()).toBe('Choose a category.');
    http.expectOne(referenceUrl('categories')); // the stale list is fetched again
  });
});
