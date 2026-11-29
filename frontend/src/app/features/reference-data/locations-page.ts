import { NgTemplateOutlet } from '@angular/common';
import { httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  IconAlertTriangle,
  IconBuilding,
  IconEyeOff,
  IconPlus,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { ApiErrors } from '../../core/http/api-error';
import { Button } from '../../shared/ui/button/button';
import { EmptyState } from '../../shared/ui/empty-state/empty-state';
import { StateBadge } from '../../shared/ui/state-badge/state-badge';
import { Toasts } from '../../shared/ui/toast/toast';
import { NameForm } from './name-form';
import { ReferenceActions } from './reference-actions';
import { LocationItem, MANAGE_PARAMS, ReferenceApi, referenceUrl } from './reference.api';

/** Building = 1, floor = 2, room = 3 (D10). */
export const MAX_DEPTH = 3;

export interface LocationNode {
  item: LocationItem;
  depth: number;
  children: LocationNode[];
}

/** Flat rows → tree, children sorted by name like the API's list. */
export function buildTree(rows: LocationItem[]): LocationNode[] {
  const byParent = new Map<string | null, LocationItem[]>();
  for (const row of rows) byParent.set(row.parentId, [...(byParent.get(row.parentId) ?? []), row]);
  const build = (parentId: string | null, depth: number): LocationNode[] =>
    (byParent.get(parentId) ?? []).map((item) => ({
      item,
      depth,
      children: build(item.id, depth + 1),
    }));
  return build(null, 1);
}

/**
 * Supervisor: the organization's places, as a tree of buildings, floors and rooms (CLAUDE.md §17, D10). Add a
 * building at the top and floors/rooms inside, rename in place, deactivate (hides everything inside from new
 * requests), delete only an empty place.
 */
@Component({
  selector: 'app-locations-page',
  imports: [
    NgTemplateOutlet,
    TranslocoDirective,
    TablerIconComponent,
    Button,
    EmptyState,
    StateBadge,
    NameForm,
  ],
  providers: [ReferenceActions],
  templateUrl: './locations-page.html',
  styleUrl: './reference-page.scss',
})
export class LocationsPage {
  private readonly api = inject(ReferenceApi);
  private readonly toasts = inject(Toasts);
  protected readonly actions = inject(ReferenceActions);
  protected readonly apiErrors = inject(ApiErrors);

  protected readonly locations = httpResource<LocationItem[]>(() => ({
    url: referenceUrl('locations'),
    params: MANAGE_PARAMS,
  }));
  protected readonly tree = computed(() => buildTree(this.locations.value() ?? []));
  protected readonly editing = signal<string | null>(null);
  /** The place getting a new floor or room. */
  protected readonly addingTo = signal<string | null>(null);
  protected readonly maxDepth = MAX_DEPTH;
  protected readonly icons = {
    empty: IconBuilding,
    off: IconEyeOff,
    add: IconPlus,
    alert: IconAlertTriangle,
  };
  protected readonly reload = () => this.locations.reload();

  protected readonly addBuilding = (name: string) => this.create(name, null);

  protected addInside(parent: LocationItem) {
    return async (name: string) => {
      await this.create(name, parent.id);
      this.addingTo.set(null);
    };
  }

  protected rename(item: LocationItem) {
    return async (name: string) => {
      await this.api.rename('locations', item.id, name);
      this.toasts.show('reference.saved');
      this.editing.set(null);
      this.reload();
    };
  }

  private async create(name: string, parentId: string | null): Promise<void> {
    await this.api.create('locations', name, parentId);
    this.toasts.show('reference.added', { name });
    this.reload();
  }
}
