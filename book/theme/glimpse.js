// Join the excerpts before mdBook highlights them and adds a copy button.
for (const tab of document.querySelectorAll('.mist-tour .mdbook-tab-content')) {
    if (tab.dataset.tabname === 'Full program') continue;

    const blocks = Array.from(tab.querySelectorAll(':scope > pre > code'));
    if (!blocks.length) continue;

    const excerpts = blocks.map(block => {
        const lines = block.textContent.split('\n');
        const content = lines.filter(line => line.trim());
        const margin = Math.min(...content.map(line => line.search(/\S/)));
        return lines.map(line => line.slice(margin)).join('\n');
    });

    blocks[0].textContent = excerpts.join('\n');
    for (const block of blocks.slice(1)) block.parentElement.remove();
}
