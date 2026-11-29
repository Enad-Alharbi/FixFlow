import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideTestTranslations } from '../../core/i18n/testing';
import { NameForm } from './name-form';

describe('NameForm', () => {
  it("shows the API's field error under the field and keeps what was typed", async () => {
    TestBed.configureTestingModule({ imports: [NameForm], providers: [provideTestTranslations()] });
    const fixture = TestBed.createComponent(NameForm);
    const action = vi.fn().mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'validation.failed', errors: { name: ['category.name_taken'] } },
      }),
    );
    fixture.componentRef.setInput('label', 'New category');
    fixture.componentRef.setInput('submitLabel', 'Add');
    fixture.componentRef.setInput('cancellable', false);
    fixture.componentRef.setInput('action', action);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const input = el.querySelector('input')!;
    input.value = ' Plumbing ';
    input.dispatchEvent(new Event('input'));
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.textContent).toContain('This category already exists.');
    });
    expect(action).toHaveBeenCalledWith('Plumbing');
    expect(input.value).toBe(' Plumbing ');
  });
});
