import { Component, computed, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { IconArrowLeft, TablerIconComponent } from '@tabler/icons-angular';
import { AuthService } from '../../core/auth/auth.service';
import { Toasts } from '../../shared/ui/toast/toast';
import { RequestForm } from './request-form';
import { RequestDetails, requestNumber } from './requests.api';

/** Report a problem (Requesters and Supervisors, D2): the shared request form, then the new request's page. */
@Component({
  selector: 'app-request-create',
  imports: [RouterLink, TranslocoDirective, TablerIconComponent, RequestForm],
  templateUrl: './request-create.html',
  styleUrl: './request-create.scss',
})
export class RequestCreate {
  private readonly router = inject(Router);
  private readonly toasts = inject(Toasts);
  private readonly auth = inject(AuthService);

  protected readonly isSupervisor = computed(() => this.auth.user()?.role === 'Supervisor');
  protected readonly icons = { back: IconArrowLeft };

  protected async created(request: RequestDetails): Promise<void> {
    this.toasts.show('requests.created', { number: requestNumber(request.number) });
    await this.router.navigate(['/requests', request.id]);
  }

  protected back(): Promise<boolean> {
    return this.router.navigate(['/requests']);
  }
}
