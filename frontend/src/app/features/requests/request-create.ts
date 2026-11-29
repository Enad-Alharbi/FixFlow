import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { IconAlertTriangle, IconArrowLeft, TablerIconComponent } from '@tabler/icons-angular';
import { AuthService } from '../../core/auth/auth.service';
import { coded, serverFieldCodes, shownCode } from '../../core/forms/coded';
import { ApiErrors } from '../../core/http/api-error';
import { Button } from '../../shared/ui/button/button';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { Toasts } from '../../shared/ui/toast/toast';
import { CategoryItem, LocationItem, referenceUrl } from '../reference-data/reference.api';
import { placeOptions } from './place-options';
import {
  API_PRIORITIES,
  ApiPriority,
  RequestsApi,
  priorityKey,
  requestNumber,
} from './requests.api';

const TITLE_MIN = 3;
const TITLE_MAX = 200;
const DESCRIPTION_MAX = 4000;

/**
 * Report a problem (Requesters and Supervisors, D2). The same checks and error codes as the API, so one translation
 * serves both; the API stays the authority (it also refuses an inactive category or place).
 */
@Component({
  selector: 'app-request-create',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    TranslocoDirective,
    TablerIconComponent,
    Button,
    Field,
    FieldInput,
  ],
  templateUrl: './request-create.html',
  styleUrl: './request-create.scss',
})
export class RequestCreate {
  private readonly api = inject(RequestsApi);
  private readonly router = inject(Router);
  private readonly toasts = inject(Toasts);
  private readonly auth = inject(AuthService);
  protected readonly apiErrors = inject(ApiErrors);

  // Only what can be chosen: the API leaves out inactive categories and places for this call.
  protected readonly categories = httpResource<CategoryItem[]>(() => referenceUrl('categories'));
  private readonly locations = httpResource<LocationItem[]>(() => referenceUrl('locations'));
  protected readonly places = computed(() => placeOptions(this.locations.value() ?? []));
  protected readonly noCategories = computed(
    () => this.categories.hasValue() && this.categories.value().length === 0,
  );
  protected readonly isSupervisor = computed(() => this.auth.user()?.role === 'Supervisor');

  protected readonly form = new FormGroup({
    title: new FormControl('', {
      nonNullable: true,
      validators: [
        coded(
          'request.title_invalid',
          (v) => v.trim().length >= TITLE_MIN && v.trim().length <= TITLE_MAX,
        ),
      ],
    }),
    description: new FormControl('', {
      nonNullable: true,
      validators: [
        coded(
          'request.description_invalid',
          (v) => v.trim().length > 0 && v.trim().length <= DESCRIPTION_MAX,
        ),
      ],
    }),
    categoryId: new FormControl('', {
      nonNullable: true,
      validators: [coded('request.category_invalid', (v) => v !== '')],
    }),
    locationId: new FormControl('', { nonNullable: true }), // '' = not given (optional, D26)
    suggestedPriority: new FormControl<ApiPriority>('Medium', { nonNullable: true }),
  });

  protected readonly priorities = API_PRIORITIES;
  protected readonly priorityKey = priorityKey;
  protected readonly limits = { title: TITLE_MAX, description: DESCRIPTION_MAX };
  protected readonly submitted = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<unknown>(null);
  protected readonly serverCodes = signal<Record<string, string>>({});
  protected readonly icons = { back: IconArrowLeft, alert: IconAlertTriangle };

  constructor() {
    // A server error belongs to the value that caused it: editing clears it.
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.clearServerErrors());
  }

  protected fieldError(
    name: keyof typeof this.form.controls,
    t: (key: string) => string,
  ): string | null {
    const code = shownCode(this.form.controls[name], this.submitted(), this.serverCodes()[name]);
    return code ? t(this.apiErrors.codeKey(code)) : null;
  }

  protected async submit(): Promise<void> {
    this.submitted.set(true);
    this.clearServerErrors();
    if (this.form.invalid || this.saving()) return;

    const value = this.form.getRawValue();
    this.saving.set(true);
    try {
      const created = await this.api.create({
        title: value.title.trim(),
        description: value.description.trim(),
        categoryId: value.categoryId,
        locationId: value.locationId || null,
        suggestedPriority: value.suggestedPriority,
      });
      this.toasts.show('requests.created', { number: requestNumber(created.number) });
      await this.router.navigate(['/requests']);
    } catch (error) {
      this.error.set(error);
      this.serverCodes.set(serverFieldCodes(error));
      // An inactive choice went stale while the form was open: offer the fresh lists.
      if (this.serverCodes()['categoryId']) this.categories.reload();
      if (this.serverCodes()['locationId']) this.locations.reload();
    } finally {
      this.saving.set(false);
    }
  }

  /** Field errors show under their fields; anything else (network, server) goes in the alert. */
  protected alertKey(): string | null {
    const error = this.error();
    if (!error) return null;
    const isValidation = error instanceof HttpErrorResponse && error.status === 400;
    return isValidation ? 'errors.validation.failed' : this.apiErrors.key(error);
  }

  private clearServerErrors(): void {
    this.error.set(null);
    this.serverCodes.set({});
  }
}
