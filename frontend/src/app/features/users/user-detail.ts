import { Dialog } from '@angular/cdk/dialog';
import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { IconAlertTriangle, IconArrowLeft, TablerIconComponent } from '@tabler/icons-angular';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { serverFieldCodes } from '../../core/forms/coded';
import { ApiErrors } from '../../core/http/api-error';
import { LocalDatePipe } from '../../core/i18n/local-date.pipe';
import { Button } from '../../shared/ui/button/button';
import { Confirm, dialogOptions } from '../../shared/ui/dialog/dialog';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { Toasts } from '../../shared/ui/toast/toast';
import { TENANT_ROLES, TenantRole, UserFields, createUserForm } from './user-fields/user-fields';
import { TENANTS_URL, TenantDetails } from '../platform/tenants/tenants.api';
import { AccountStateBadge } from './account-state-badge';
import { EraseUserData, EraseUserDialog, SetPasswordData, SetPasswordDialog } from './user-dialogs';
import { UserDetails, UsersApi, accountState } from './users.api';

type AccountAction = 'deactivate' | 'reactivate' | 'unlock' | 'delete' | 'restore';

/**
 * One tenant user: profile, role, and account actions (CLAUDE.md §7.4, §10.1). Serves both planes: the Platform
 * Admin (/platform/tenants/:tenantId/users/:id) and a Supervisor (/users/:id, own tenant only). A deleted user is
 * only ever seen by the admin and can be restored or permanently deleted. Nobody is offered deactivating, deleting or
 * resetting the password of themselves. The API enforces every rule (last Supervisor D18, self D20) and this page shows its answer.
 */
@Component({
  selector: 'app-user-detail',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    TranslocoDirective,
    TablerIconComponent,
    LocalDatePipe,
    Button,
    Field,
    FieldInput,
    UserFields,
    AccountStateBadge,
  ],
  templateUrl: './user-detail.html',
  styleUrl: './user-detail.scss',
})
export class UserDetail {
  private readonly api = inject(UsersApi);
  private readonly confirm = inject(Confirm);
  private readonly dialog = inject(Dialog);
  private readonly toasts = inject(Toasts);
  private readonly transloco = inject(TranslocoService);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  protected readonly apiErrors = inject(ApiErrors);
  protected readonly admin = this.auth.isPlatformAdmin;

  // Route parameters. A Supervisor's route has no tenantId: their tenant comes from the token.
  readonly tenantId = input<string>();
  readonly id = input.required<string>();

  protected readonly user = httpResource<UserDetails>(() =>
    this.api.itemUrl(this.tenantId(), this.id()),
  );
  protected readonly tenant = httpResource<TenantDetails>(() =>
    this.admin() ? `${TENANTS_URL}/${this.tenantId()}` : undefined,
  );
  protected readonly tenantName = computed(() =>
    this.admin() ? this.tenant.value()?.name : this.auth.user()?.tenant?.name,
  );
  protected readonly back = computed(() =>
    this.admin() ? ['/platform/tenants', this.tenantId()] : ['/users'],
  );
  protected readonly isSelf = computed(() => this.user.value()?.id === this.auth.user()?.id);
  protected readonly state = computed(() =>
    this.user.hasValue() ? accountState(this.user.value()) : null,
  );

  protected readonly form = createUserForm();
  protected readonly role = new FormControl<TenantRole>('Requester', { nonNullable: true });
  protected readonly roles = TENANT_ROLES;
  protected readonly submitted = signal(false);
  protected readonly busy = signal<string | null>(null);
  protected readonly error = signal<unknown>(null);
  protected readonly serverCodes = signal<Record<string, string>>({});
  protected readonly icons = { back: IconArrowLeft, alert: IconAlertTriangle };

  /** The profile as stored; the form resets only when THIS changes, so an unlock doesn't wipe typed edits. */
  private readonly storedProfile = computed(() => {
    if (!this.user.hasValue()) return null;
    const u = this.user.value();
    return JSON.stringify([u.displayName, u.userName, u.email, u.phone, u.role, u.isDeleted]);
  });

  constructor() {
    // Role and password have their own actions, so the profile form leaves them out.
    this.form.controls.role.disable();
    this.form.controls.password.disable();

    effect(() => {
      if (!this.storedProfile()) return;
      const u = untracked(() => this.user.value()!);
      this.form.reset({
        displayName: u.displayName,
        userName: u.userName,
        email: u.email,
        phone: u.phone ?? '',
      });
      this.role.setValue(u.role);
      this.submitted.set(false);
      // A deleted user is read-only until restored.
      if (u.isDeleted) {
        this.form.disable();
        this.role.disable();
      } else {
        this.form.enable();
        this.form.controls.role.disable();
        this.form.controls.password.disable();
        this.role.enable();
      }
    });
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.serverCodes.set({}));
  }

  protected async saveProfile(event: Event): Promise<void> {
    event.preventDefault();
    this.submitted.set(true);
    if (this.form.invalid) return;
    const { displayName, userName, email, phone } = this.form.getRawValue();
    await this.run(
      'save',
      () => this.api.update(this.tenantId(), this.id(), { displayName, userName, email, phone }),
      'users.saved',
    );
  }

  protected async changeRole(): Promise<void> {
    const role = this.role.value;
    const ok = await this.confirm.ask({
      title: this.transloco.translate('users.roleConfirm.title', {
        role: this.transloco.translate(`roles.${role}`),
      }),
      message: this.transloco.translate('users.roleConfirm.message'),
      confirm: this.transloco.translate('users.changeRole'),
    });
    if (ok)
      await this.run(
        'role',
        () => this.api.changeRole(this.tenantId(), this.id(), role),
        'users.roleChanged',
      );
  }

  protected async setPassword(): Promise<void> {
    const title = this.transloco.translate('users.setPasswordFor', {
      name: this.user.value()?.displayName,
    });
    const ref = this.dialog.open<UserDetails, SetPasswordData>(
      SetPasswordDialog,
      dialogOptions(title, { tenantId: this.tenantId(), userId: this.id(), title }),
    );
    const updated = await firstValueFrom(ref.closed);
    if (!updated) return;
    this.user.set(updated);
    this.toasts.show('users.passwordSet');
  }

  /** Deactivate and delete are confirmed first; the rest are easy to undo. */
  protected async act(action: AccountAction): Promise<void> {
    const name = this.user.value()?.displayName;
    if (action === 'deactivate' || action === 'delete') {
      const ok = await this.confirm.ask({
        title: this.transloco.translate(`users.actions.${action}.title`, { name }),
        // Only the admin can restore, so a Supervisor is told who to ask instead.
        message: this.transloco.translate(
          `users.actions.${action}.${action === 'delete' && !this.admin() ? 'messageTenant' : 'message'}`,
        ),
        confirm: this.transloco.translate(`users.actions.${action}.button`),
        danger: true,
      });
      if (!ok) return;
    }
    const call =
      action === 'delete'
        ? () => this.api.delete(this.tenantId(), this.id())
        : () => this.api.act(this.tenantId(), this.id(), action);
    const done = await this.run(action, call, `users.actions.${action}.done`, { name });
    // A Supervisor never sees deleted users, so the page they were on is gone for them.
    if (done && action === 'delete' && !this.admin()) await this.router.navigateByUrl('/users');
  }

  protected async erase(): Promise<void> {
    const current = this.user.value();
    if (!current) return;
    const title = this.transloco.translate('users.erase.title', { name: current.displayName });
    const ref = this.dialog.open<boolean, EraseUserData>(
      EraseUserDialog,
      dialogOptions(title, {
        tenantId: current.tenantId,
        userId: current.id,
        userName: current.userName,
        title,
      }),
    );
    if (!(await firstValueFrom(ref.closed))) return;
    this.toasts.show('users.erase.done');
    await this.router.navigateByUrl('/platform/users/deleted'); // this page no longer exists
  }

  /** One request at a time; on success show the API's copy of the user, on failure its error. */
  private async run(
    name: string,
    call: () => Promise<UserDetails>,
    doneKey: string,
    params?: Record<string, unknown>,
  ): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(name);
    this.error.set(null);
    try {
      this.user.set(await call());
      this.toasts.show(doneKey, params);
      return true;
    } catch (error) {
      this.error.set(error);
      this.serverCodes.set(serverFieldCodes(error));
      return false;
    } finally {
      this.busy.set(null);
    }
  }

  protected alertKey(): string | null {
    const error = this.error();
    if (!error) return null;
    if (error instanceof HttpErrorResponse && error.status === 400)
      return 'errors.validation.failed';
    return this.apiErrors.key(error);
  }
}
