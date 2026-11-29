import { Component, computed, inject } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { ProfileApi } from '../auth/profile.api';
import { LanguageService } from './language.service';

/**
 * Offers the other language, named in that language ("العربية" while in English, "English" while in Arabic).
 * Signed in, the choice is also saved to the user's profile, so it follows them to other devices.
 */
@Component({
  selector: 'app-language-switcher',
  imports: [TranslocoDirective],
  template: `
    <button
      *transloco="let t"
      type="button"
      class="switch"
      [attr.lang]="target()"
      (click)="switch()"
    >
      {{ t('language.names.' + target()) }}
    </button>
  `,
  styles: `
    .switch {
      min-block-size: var(--space-9);
      padding-inline: var(--space-3);
      border: var(--border-width) solid var(--color-border);
      border-radius: var(--radius-md);
      background: var(--color-surface);
      color: var(--color-text); /* its own colour: it sits on light and dark bars */
      font-family: var(--font-display);
      font-weight: var(--fw-semibold);
      cursor: pointer;
    }

    .switch:hover {
      border-color: var(--color-text-muted);
    }

    .switch:lang(ar) {
      font-family: var(--font-arabic);
      font-size: var(--fs-sm);
    }
  `,
})
export class LanguageSwitcher {
  protected readonly language = inject(LanguageService);
  private readonly profile = inject(ProfileApi);
  protected readonly target = computed(() => (this.language.language() === 'ar' ? 'en' : 'ar'));

  protected async switch(): Promise<void> {
    const language = this.target();
    await this.language.use(language);
    // Not fatal: the switch already happened here and is saved on this device.
    await this.profile.saveLanguage(language).catch(() => undefined);
  }
}
