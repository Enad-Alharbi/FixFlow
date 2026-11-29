import { LocationItem, LocationNode, buildTree } from '../reference-data/reference.api';

export interface PlaceOption {
  id: string;
  /** "Main building › Floor 1 › Room 101": the whole path, so a native <select> stays unambiguous. */
  label: string;
}

/**
 * Tree order (each building, then its floors, then their rooms). A row whose parent isn't in the list (inactive, so
 * left out by the API) is left out with it, because buildTree only reaches rows from the top.
 */
export function placeOptions(items: LocationItem[]): PlaceOption[] {
  const flatten = (nodes: LocationNode[], path: string[]): PlaceOption[] =>
    nodes.flatMap((node) => {
      const itemPath = [...path, node.item.name];
      return [
        { id: node.item.id, label: itemPath.join(' › ') },
        ...flatten(node.children, itemPath),
      ];
    });
  return flatten(buildTree(items), []);
}
