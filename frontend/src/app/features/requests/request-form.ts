import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { IconAlertTriangle, TablerIconComponent } from '@tabler/icons-angular';
import { AuthService } from '../../core/auth/auth.service';
import { apiErrorCode, ApiErrors } from '../../core/http/api-error';
import { coded, serverFieldCodes, shownCode } from '../../core/forms/coded';
import { Button } from '../../shared/ui/button/button';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { CategoryItem, LocationItem, referenceUrl } from '../reference-data/reference.api';
import { PlaceOption, placeOptions } from './place-options';
import {
  API_PRIORITIES,
  ApiPriority,
  RequestDetails,
  RequestsApi,
  priorityKey,
} from './requests.api';

const TITLE_MIN = 3;
const TITLE_MAX = 200;
const DESCRIPTION_MAX = 4000;

/**
 * The request form, for a new request and for changing one. On an existing request it shows only what the server's
 * `actions` allow: the owner's details while Submitted ("edit"), the Supervisor's final priority ("triage"), and
 * category and place for either. It always sends the whole state (D26), so fields it hides go back unchanged.
 * Same checks and error codes as the API; the API stays the authority.
 */
@Component({
  selector: 'app-request-form',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    TranslocoDirective,
    TablerIconComponent,
    Button,
    Field,
    FieldInput,
  ],
  templateUrl: './request-form.html',
  styleUrl: './request-form.scss',
})
export class RequestForm {
  private readonly api = inject(RequestsApi);
  private readonly auth = inject(AuthService);
  protected readonly apiErrors = inject(ApiErrors);

  /** null = a new request. */
  readonly request = input<RequestDetails | null>(null);
  readonly submitLabel = input.required<string>();
  readonly saved = output<RequestDetails>();
  readonly cancelled = output();
  /** Someone else saved first (409): the page reloads the request, which resets this form to their version. */
  readonly conflict = output();

  protected readonly canEdit = computed(() => {
    const request = this.request();
    return !request || request.actions.includes('edit');
  });
  protected readonly canTriage = computed(() => !!this.request()?.actions.includes('triage'));
  protected readonly isSupervisor = computed(() => this.auth.user()?.role === 'Supervisor');

  // Only what can be chosen now (the API leaves out inactive rows for this call)…
  protected readonly categoryList = httpResource<CategoryItem[]>(() => referenceUrl('categories'));
  private readonly locationList = httpResource<LocationItem[]>(() => referenceUrl('locations'));
  // …plus the request's current choice, which stays valid even if it was deactivated since (D25).
  protected readonly categories = computed(() => {
    const list = this.categoryList.value() ?? [];
    const request = this.request();
    return request && !list.some((c) => c.id === request.categoryId)
      ? [{ id: request.categoryId, name: request.categoryName, isActive: false }, ...list]
      : list;
  });
  protected readonly places = computed<PlaceOption[]>(() => {
    const list = placeOptions(this.locationList.value() ?? []);
    const request = this.request();
    return request?.locationId && !list.some((p) => p.id === request.locationId)
      ? [{ id: request.locationId, label: request.locationPath.join(' › ') }, ...list]
      : list;
  });
  protected readonly noCategories = computed(
    () => this.categoryList.hasValue() && this.categories().length === 0,
  );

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
    priority: new FormControl<ApiPriority | ''>('', { nonNullable: true }), // '' = not set yet (D8)
  });

  protected readonly priorities = API_PRIORITIES;
  protected readonly priorityKey = priorityKey;
  protected readonly limits = { title: TITLE_MAX, description: DESCRIPTION_MAX };
  protected readonly submitted = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<unknown>(null);
  protected readonly serverCodes = signal<Record<string, string>>({});
  protected readonly icons = { alert: IconAlertTriangle };

  constructor() {
    // Fill from the request, again whenever a newer version arrives (after a conflict, for instance).
    effect(() => {
      const request = this.request();
      if (!request) return;
      this.form.reset({
        title: request.title,
        description: request.description,
        categoryId: request.categoryId,
        locationId: request.locationId ?? '',
        suggestedPriority: request.suggestedPriority,
        priority: request.priority ?? '',
      });
      // Disabled controls skip validation; getRawValue still sends them unchanged.
      for (const name of ['title', 'description', 'suggestedPriority'] as const)
        if (this.canEdit()) this.form.controls[name].enable();
        else this.form.controls[name].disable();
      this.submitted.set(false);
    });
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
    const body = {
      title: value.title.trim(),
      description: value.description.trim(),
      categoryId: value.categoryId,
      locationId: value.locationId || null,
      suggestedPriority: value.suggestedPriority,
    };
    const request = this.request();
    this.saving.set(true);
    try {
      this.saved.emit(
        request
          ? await this.api.update(request.id, {
              ...body,
              priority: value.priority || null,
              rowVersion: request.rowVersion,
            })
          : await this.api.create(body),
      );
    } catch (error) {
      this.error.set(error);
      this.serverCodes.set(serverFieldCodes(error));
      if (apiErrorCode(error) === 'concurrency.conflict') this.conflict.emit();
      // A choice that went stale while the form was open: offer the fresh lists.
      if (this.serverCodes()['categoryId']) this.categoryList.reload();
      if (this.serverCodes()['locationId']) this.locationList.reload();
    } finally {
      this.saving.set(false);
    }
  }

  /** Field errors show under their fields; anything else (conflict, network, server) goes in the alert. */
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
