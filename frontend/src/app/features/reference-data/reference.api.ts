import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';

/** Mirrors Features/Categories and Features/Locations (Phase 6). */
export interface CategoryItem {
  id: string;
  name: string;
  isActive: boolean;
}

/** A flat row; the page builds the tree from parentId (D10: at most 3 levels). */
export interface LocationItem extends CategoryItem {
  parentId: string | null;
}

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

export type ReferenceKind = 'categories' | 'locations';

/** The Supervisor's view: inactive rows included. The tenant comes from the token, never the URL. */
export const referenceUrl = (kind: ReferenceKind) => `${environment.apiUrl}/api/${kind}`;
export const MANAGE_PARAMS = { includeInactive: true };

/** Writes for both kinds: they share the same endpoints and rules. */
@Injectable({ providedIn: 'root' })
export class ReferenceApi {
  private readonly http = inject(HttpClient);

  /** parentId: locations only. */
  create(kind: ReferenceKind, name: string, parentId?: string | null): Promise<LocationItem> {
    return firstValueFrom(this.http.post<LocationItem>(referenceUrl(kind), { name, parentId }));
  }

  rename(kind: ReferenceKind, id: string, name: string): Promise<LocationItem> {
    return firstValueFrom(this.http.put<LocationItem>(`${referenceUrl(kind)}/${id}`, { name }));
  }

  setActive(kind: ReferenceKind, id: string, active: boolean): Promise<LocationItem> {
    const action = active ? 'reactivate' : 'deactivate';
    return firstValueFrom(
      this.http.post<LocationItem>(`${referenceUrl(kind)}/${id}/${action}`, null),
    );
  }

  delete(kind: ReferenceKind, id: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${referenceUrl(kind)}/${id}`));
  }
}
