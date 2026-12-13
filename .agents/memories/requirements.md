---
id: requirements
title: Requirement Analysis
content: Requirement Analysis memo for this mod
---

# Overview

This library aims to create a mod for RimWorld that provides high-capacity storage.

# Required Resources

- Object visual textures
  - Keep in mind that the object must be rotatable
- Command palette textures
  - Icon for checking storage contents
  - Icon for the button to toggle whether the market value of stored items is reflected in colony wealth
  - Icon for the button to toggle the refrigeration function ON/OFF
- Core DLL
- Object definition files
- Various definition files for storing and retrieving items
- Research definition files for unlocking the object


# Non-Functional Requirements

## Object Design
  - The in-game size of the object is WxH = 2x2 (tiles)
  - Match RimWorld's vanilla art style
  - Design it to resemble the "Archonexus core"
  - Since there is no storage capacity limit and stored items are not displayed, design the object accordingly.
  - Change the visual appearance depending on whether the refrigeration function (described below) is OFF or ON

## Command Palette

- In addition to the default buttons provided, display the following buttons on the command palette:
  - A button to check the items in storage (hereafter, the "Check Contents" button)
    - Use the "checking storage contents" texture mentioned above for this button's icon.
  - A button to toggle ON/OFF whether the market value of items stored in the storage is reflected in colony wealth (hereafter, the "Wealth Count Switch")
    - Use the "button to toggle whether the market value of stored items is reflected in colony wealth" texture mentioned above for this button's icon.
  - A button to toggle the refrigeration function ON/OFF (hereafter, the "Refrigeration Switch")
    - Use the "button to toggle the refrigeration function ON/OFF" texture mentioned above for this button's icon.
  - A button to toggle whether ejected items are set to forbidden (hereafter, the "Forbid Switch")
    - The icon may use the default forbid button with an ON/OFF toggle

## Search Window for Stored Items (hereafter, the Search Window)

- Display the following components in this window:
  - Keyword search
  - Category filter
  - Selectable list showing items and quantities (including reserved quantities when items are claimed by active jobs)
  - Item description
  - Item attribute summary
  - "Show details of the selected item" button
    - The so-called "i" (info) button
  - Quantity input field (hereafter, "Quantity")
    - Clearly state that if left empty or set to 0, 1 stack will be retrieved
  - "Retrieve" button
  - "Equip" button
  - "Equip as Sidearm" button

# Functional Requirements

## Research

- Tech level: "Ultratech"
- Include a name and description that match the game and the object
- Prerequisite research: Complex furniture
- Research cost (work amount): 5,520

## Object

- The object is rotatable
- The object has no Hit Points (HP) attribute concept itself (it has no HP stat, cannot take damage, cannot be repaired, and cannot be destroyed by HP depletion)
- Even when placed next to a wall, it does not obstruct Pawns from installing, uninstalling, or repairing wall-mounted items
- The object functions as a storage building like a shelf.
  - Has the default storage filter and link functions
  - Allows storing minified buildings (`Buildings`), while disallowing `Plants` and nested `ArchoStorage_Core` buildings (including minified ones)
- The object can be uninstalled and reinstalled
  - Uninstalling stashes stored items into an internal container without dropping or destroying them, preserving switch states and storage settings across reinstall
- When items are stored in the object, they are treated as items inside the object.
  - No upper limit on storage quantity
    - Therefore, **care must be taken so that storing huge quantities of items (e.g., 50,000 robes) does not significantly impact game performance.**
- When items are stored in the object, those items are hidden from view
- When the object is deconstructed (deconstruct, not uninstall), the stored items are destroyed (vanish)
  - If the object is forcibly destroyed by engine events (e.g., overhead mountain collapse or dev tools via `KillFinalize`), stored items are dropped nearby in stack-limit-clamped stacks as a safety fallback
- Storing items does not interfere with multiple Pawns searching for, retrieving, or storing items
- To achieve the above, stored items are kept as hidden, unselectable physical entities on the object's map cells while spawned, applying 4-cell distribution and beyond-limit stack merging to all stackable items and O(1)-indexed tracking for non-stackables (stashing into an internal container only when uninstalled/minified).
- Provides a refrigeration function
- Provides a function to choose whether the market value of stored items is counted toward colony wealth
- Storing items requires no power. However, when the refrigeration function is enabled, it consumes a fixed 1,200W of power regardless of the number of stored items
  - If power consumption exceeds power generation (or power is lost), the refrigeration function is disabled until power generation exceeds consumption by at least the 1,200W refrigeration demand

## Command Palette
- When multiple objects are selected and the values of each switch button differ among them, that switch is treated as "OFF"
- When multiple objects are selected and a switch button is toggled, apply the change to all selected objects
- When multiple objects are selected and the "Check Contents" button is clicked, open a single Search Window inspecting all selected spawned objects together

## Wealth Count Switch
  - When the Wealth Count Switch is ON, the market value of stored items is counted toward colony wealth (both while spawned and while uninstalled/minified).
  - When the Wealth Count Switch is OFF, the market value of stored items is not counted toward colony wealth (both while spawned and while uninstalled/minified).
  - Default: ON

## Refrigeration Switch
  - When the Refrigeration Switch is ON (and sustained by grid power), rotting and melting of stored items are stopped.
  - When the Refrigeration Switch is OFF (or suspended due to power deficit/disconnection), rotting and melting of stored items start or continue; if uninstalled while OFF, elapsed unrefrigerated rot and temperature damage are evaluated upon reinstallation.
  - Default: ON

## Forbid Switch
  - When the Forbid Switch is ON and stored items are retrieved using the "Retrieve" button, the retrieved items are set to forbidden.
  - When the Forbid Switch is OFF and stored items are retrieved using the "Retrieve" button, the retrieved items are set to allowed.
  - Default: ON

## Checking Items in Storage
  - The list presents currently stored items grouped by item type (per inspected storage core when multiple cores are selected)
    - However, items with different attributes (material, quality, hit points, taint, biocoding, style, color, rot stage/progress bucket, meal ingredients, minified inner building, or book/readable attributes such as title, flavor, reading outcomes, mental break chance/intensity, and joy factor) are treated as separate items
  - Clicking the Check Contents button from the command palette opens the Search Window.
  - Stored items can be searched by keyword using the keyword search (matching display name, defName, material, and description case-insensitively)
  - Stored items can be searched by category using the category filter
  - If an item is stackable, allow specifying a quantity up to 1 stack in the Quantity input field (clamped to `min(stackLimit, availableCount)`)
    - If left empty or set to 0, 1 stack is retrieved
    - If an item is non-stackable (`stackLimit == 1`), the Quantity input field is disabled and fixed to `1`
  - Enable the following button only when an item is selected from the list, the owning storage core is still spawned/valid, and it has unreserved stock available (`available > 0`):
    - "Retrieve" button
  - Enable the following button only when an item is selected from the list, the owning storage core is still spawned/valid, it has unreserved stock available (`available > 0`), and the item is equippable:
    - "Equip" button
  - Enable the following button only when an item is selected from the list, the owning storage core is still spawned/valid, it has unreserved stock available (`available > 0`), the item is equippable as a weapon/sidearm, and either (Simple Sidearms or Simple Sidearms - Reworked) is installed:
    - "Equip as Sidearm" button
  - Clicking the "Retrieve" button spawns and ejects the selected item(s) around the object.
  - Clicking the "Equip" button opens a dropdown menu to select an eligible colonist (checking biocoding for both apparel and weapons, body parts for apparel, and non-violent restriction for weapons), and the selected colonist equips the item (re-verifying eligibility on arrival and safely dropping the item nearby if equipping fails).
  - Clicking the "Equip as Sidearm" button opens a dropdown menu to select an eligible colonist, and the selected colonist equips the item as a sidearm (falling back to dropping the item nearby if the sidearm mod declines or fails).
