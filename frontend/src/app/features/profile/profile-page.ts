import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import { IconAlertTriangle, IconEye, IconEyeOff, TablerIconComponent } from '@tabler/icons-angular';
import { isValidPassword } from '../../core/auth/account-rules';
import { AuthService } from '../../core/auth/auth.service';
import { ProfileApi } from '../../core/auth/profile.api';
import { coded, serverFieldCodes, shownCode } from '../../core/forms/coded';
import { ApiErrors } from '../../core/http/api-error';
import { Language, LanguageService } from '../../core/i18n/language.service';
import { LocalDatePipe } from '../../core/i18n/local-date.pipe';
import { Button } from '../../shared/ui/button/button';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { PasswordChecklist } from '../../shared/ui/password-checklist/password-checklist';
import { Toasts } from '../../shared/ui/toast/toast';

type PasswordField = 'currentPassword' | 'newPassword' | 'confirmPassword';

/**
 * Your own profile, for every signed-in user in either plane (CLAUDE.md §7.4, Phase 5): display name, phone,
 * preferred language, and changing your password with the current one. Email, username and role are shown
 * read-only (D22): a Supervisor or the Platform Admin changes them.
 */
@Component({
  selector: 'app-profile-page',
  imports: [
    ReactiveFormsModule,
    TranslocoDirective,
    TablerIconComponent,
    LocalDatePipe,
    Button,
    Field,
    FieldInput,
    PasswordChecklist,
  ],
  templateUrl: './profile-page.html',
  styleUrl: './profile-page.scss',
})
export class ProfilePage {
  private readonly api = inject(ProfileApi);
  private readonly language = inject(LanguageService);
  private readonly toasts = inject(Toasts);
  protected readonly apiErrors = inject(ApiErrors);
  protected readonly user = inject(AuthService).user;

  // ---- Profile ----

  protected readonly profile = new FormGroup({
    displayName: new FormControl('', {
      nonNullable: true,
      validators: [
        coded('user.display_name_invalid', (v) => v.trim().length >= 2 && v.trim().length <= 100),
      ],
    }),
    phone: new FormControl('', { nonNullable: true }), // optional; the server checks the format
    // '' = no preference (the organization's language decides).
    preferredLanguage: new FormControl<Language | ''>('', { nonNullable: true }),
  });
  protected readonly profileSubmitted = signal(false);
  protected readonly profileServerCodes = signal<Record<string, string>>({});
  protected readonly profileError = signal<unknown>(null);
  protected readonly savingProfile = signal(false);

  // ---- Password ----

  protected readonly password = new FormGroup({
    currentPassword: new FormControl('', { nonNullable: true }),
    newPassword: new FormControl('', { nonNullable: true }),
    confirmPassword: new FormControl('', { nonNullable: true }),
  });
  private readonly passwordValue = toSignal(this.password.valueChanges, {
    initialValue: this.password.getRawValue(),
  });
  protected readonly newPassword = computed(() => this.passwordValue().newPassword ?? '');
  protected readonly passwordSubmitted = signal(false);
  protected readonly passwordServerCodes = signal<Record<string, string>>({});
  protected readonly passwordError = signal<unknown>(null);
  protected readonly changingPassword = signal(false);
  protected readonly showPasswords = signal(false);

  protected readonly icons = { alert: IconAlertTriangle, show: IconEye, hide: IconEyeOff };

  /** The stored profile as a value: every token refresh brings a new user object, but only real changes count. */
  private readonly storedProfile = computed(() => {
    const u = this.user();
    return u ? JSON.stringify([u.displayName, u.phone, u.preferredLanguage]) : null;
  });

  constructor() {
    // The form shows the stored profile and resets when it changes (first load, after saving, language switch).
    effect(() => {
      if (!this.storedProfile()) return;
      const u = untracked(() => this.user()!);
      untracked(() =>
        this.profile.reset({
          displayName: u.displayName,
          phone: u.phone ?? '',
          preferredLanguage: u.preferredLanguage ?? '',
        }),
      );
    });
    this.profile.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.profileServerCodes.set({}));
    this.password.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.passwordServerCodes.set({}));
  }

  protected profileFieldError(field: 'displayName' | 'phone', t: (key: string) => string) {
    const code = shownCode(
      this.profile.controls[field],
      this.profileSubmitted(),
      this.profileServerCodes()[field],
    );
    return code ? t(this.apiErrors.codeKey(code)) : null;
  }

  protected async saveProfile(event: Event): Promise<void> {
    event.preventDefault();
    this.profileSubmitted.set(true);
    if (this.profile.invalid || this.savingProfile()) return;

    this.savingProfile.set(true);
    this.profileError.set(null);
    try {
      const { displayName, phone, preferredLanguage } = this.profile.getRawValue();
      const me = await this.api.update({
        displayName,
        phone,
        preferredLanguage: preferredLanguage || null,
      });
      // A chosen language applies right away; "organization default" leaves the current one until next sign-in.
      if (me.preferredLanguage && me.preferredLanguage !== this.language.language())
        await this.language.use(me.preferredLanguage);
      this.profileSubmitted.set(false);
      this.toasts.show('profile.saved');
    } catch (error) {
      this.profileError.set(error);
      this.profileServerCodes.set(serverFieldCodes(error));
    } finally {
      this.savingProfile.set(false);
    }
  }

  /**
   * The same checks as the API (Auth/AuthService.ChangePasswordAsync), so mistakes show while typing. The API's
   * answer wins when there is one (a wrong current password is only known there).
   */
  protected passwordCode(field: PasswordField): string | null {
    const control = this.password.controls[field];
    const server = this.passwordServerCodes()[field];
    if (server) return server;
    if (!control.touched && !this.passwordSubmitted()) return null;
    const { currentPassword, newPassword, confirmPassword } = this.password.getRawValue();
    switch (field) {
      case 'currentPassword':
        return currentPassword ? null : 'validation.required';
      case 'newPassword':
        if (!isValidPassword(newPassword)) return 'user.password_too_weak';
        return newPassword === currentPassword ? 'user.password_same' : null;
      case 'confirmPassword':
        return confirmPassword === newPassword ? null : 'user.password_mismatch';
    }
  }

  protected async changePassword(event: Event): Promise<void> {
    event.preventDefault();
    this.passwordSubmitted.set(true);
    this.passwordServerCodes.set({});
    const fields: PasswordField[] = ['currentPassword', 'newPassword', 'confirmPassword'];
    if (fields.some((f) => this.passwordCode(f)) || this.changingPassword()) return;

    this.changingPassword.set(true);
    this.passwordError.set(null);
    try {
      await this.api.changePassword(this.password.getRawValue());
      this.password.reset();
      this.passwordSubmitted.set(false);
      this.showPasswords.set(false);
      this.toasts.show('profile.password.done');
    } catch (error) {
      const codes = serverFieldCodes(error);
      // Never leave a rejected current password in the field. Reset BEFORE showing the codes: the reset's value
      // change clears server codes.
      if (codes['currentPassword']) this.password.controls.currentPassword.reset();
      this.passwordError.set(error);
      this.passwordServerCodes.set(codes);
    } finally {
      this.changingPassword.set(false);
    }
  }

  /** Field errors appear under their fields; anything else (locked, too many attempts, network) as one message. */
  protected alertKey(error: unknown): string | null {
    if (!error) return null;
    return error instanceof HttpErrorResponse && error.status === 400
      ? 'errors.validation.failed'
      : this.apiErrors.key(error);
  }

  /** For the locked-account message: when the lock ends. */
  protected lockoutEnd(error: unknown): string | null {
    return error instanceof HttpErrorResponse
      ? ((error.error as { lockoutEnd?: string } | null)?.lockoutEnd ?? null)
      : null;
  }
}
