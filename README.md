# <img src="RhinoUserTextDatabase/icon.ico" width="48" align="top" /> UserText DB

![Version](https://img.shields.io/badge/version-1.1.0_Beta-blue.svg)
![Platform](https://img.shields.io/badge/platform-Rhino_8-black.svg)
![Brand](https://img.shields.io/badge/by-Enzyme-4CAF50.svg)

**UserText DB** is a powerful, lightning-fast spreadsheet interface for managing Rhino User Text attributes. Built by [Enzyme](https://www.weareenzyme.com/), it replaces Rhino's native, one-object-at-a-time attribute panel with an interactive, Excel-style grid that makes handling metadata, BIM information, and model data effortless.

## 📖 Our Story: Light-BIM & Data-Driven Design
At Enzyme, we have spent years experimenting with the concept of **"Light-BIM"**. Influenced by our 20-year experience using Archicad, and inspired by Grasshopper mentor [Ismael Sanz](https://www.linkedin.com/in/ismasanz/)'s obsession with data-driven design workflows (and Elefront), we’ve developed workflows that rely heavily on the key-value pairs of UserText in Rhino. 

Whether it is masterplanning, architectural design, or developing complex geometrical features, we leverage this data to enable computational workflows for geometry automation and data extraction. Our philosophy is simple: **Minimal input, maximum output.**

Because we seamlessly integrate our Rhino models with highly developed BIM models—interchanging data bi-directionally—we needed a tool that could handle massive amounts of metadata. Rhino's native properties panel couldn't keep up. That is why we decided to design our own Rhino plugin: to multiply the usability of Rhino's native features and enable proper spreadsheet/database workflows with absolute ease.



## Features
- **Dynamic Grouping:** Group objects by any metadata column, up to 3 levels deep.
- **Batch Editing:** Easily apply a specific UserText value to all selected objects simultaneously.
- **Save States:** Save your grid layout, column visibility, and grouping configurations directly into the Rhino document.
- **Advanced Filtering & Selection:** Use powerful search strings and regex to filter your grid and quickly select objects in the 3D model.
- **CSV Export/Import:** Seamlessly move metadata in and out of Excel.

## 🗂 View States
**What are States?**
View States allow you to save the exact configuration of your Grid Settings—which columns are visible, and what data you are focusing on—into a named profile.

**Why are they useful?**
When working on complex BIM models, you often need to switch contexts (e.g., viewing 'Structural' data vs 'Cost Estimation' data vs 'Phasing'). Instead of manually checking and unchecking 20 columns every time you change tasks, you can simply load a saved state to instantly snap your workspace into the exact column layout you need.

## 🚀 Architecture & Performance (For Developers)
UserText DB is designed from the ground up to handle massive architectural models with tens of thousands of objects without bottlenecking Rhino's main thread.

- **UI Virtualization:** The plugin leverages Eto's `TreeGridView` data virtualization. Rather than instantiating a UI text box for every single cell (which would cause memory exhaustion with 10,000+ objects), the interface only draws the exact cells currently visible on your monitor.
- **Smart Sleep Mode:** To ensure Rhino remains completely buttery smooth, the plugin "goes to sleep" when the panel is hidden (e.g., when you click away to the Layers or Properties tab). It safely unsubscribes from heavy document tracking to ignore background modeling operations. When you bring the panel back into focus, it performs a single, fast bulk-refresh.
- **Event Throttling & Fast-Bypassing:** Dropdown updates and bulk layout changes use internal circuit breakers. This forces the UI to bypass its standard grid rebuilds when updating internal lists, preventing cascading UI events that would otherwise trigger dozens of heavy LINQ filtering queries per click.
- **Schema Persistence via Rhino Strings:** Your customized grid structures, empty column placeholders, dropdown options, and view states are seamlessly serialized into lightweight JSON and stored persistently in the `RhinoDoc.Strings` dictionary. This ensures your customized database schema inherently travels inside the `.3dm` file without requiring external database setups.

---

## 🔍 Search & Filtering Cheatsheet

### Basic Search
Type any text into the filter box to instantly hide rows that don't contain your search string.
- *Example:* Typing `wood` will show only objects with "wood" in any column.

### Multi-Term Search
Separate words with commas to search for multiple terms at once (OR logic).
- *Example:* `timber, steel` matches objects that contain either "timber" OR "steel".

### Exclusion (NOT)
Prefix a term with a minus `-` to hide rows containing that term.
- *Example:* `-phase 1` will hide any objects belonging to Phase 1.

### Column-Specific Search
Use `columnName:searchTerm` to restrict your search to a specific column.
- *Example:* `mat:wood` searches for "wood" only in the Material column (the column name check is partial, so `mat:` matches `Material`).

### Regular Expressions (Regex Mode)
Enable the `.*` toggle button next to the search bar to use powerful Regular Expressions.
- `^Wall` : Starts with 'Wall'
- `Floor|Roof` : Matches 'Floor' OR 'Roof'
- `\d+` : Matches any number

---
*Created by Enzyme APD*
